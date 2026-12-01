using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Npgsql;
using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

void TraceStartup(string stage)
{
    if (Environment.GetEnvironmentVariable("ANCIENT_STARTUP_TRACE") == "1") Console.WriteLine("[startup] " + stage);
}
TraceStartup("entry");
// Migration tooling uses DesignTimeDbContextFactory, never the running world's configuration.
if (Environment.GetEnvironmentVariable("ANCIENT_EF_DESIGN_TIME") == "1") return;

var builder = WebApplication.CreateBuilder(args);
TraceStartup("configuration loaded");
// DataProtection — хранит ключи в папке, чтобы они не терялись при перезапуске
var keysPath = Path.GetFullPath(builder.Configuration["DataProtection:KeysPath"] ?? "DataProtectionKeys",
    builder.Environment.ContentRootPath);
Directory.CreateDirectory(keysPath);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
    .SetApplicationName("AncientGameServer");

// NpgsqlDataSource с динамическим JSON
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (builder.Environment.IsEnvironment("PhoneDemo"))
{
    var database = new NpgsqlConnectionStringBuilder(connectionString);
    var name = database.Database ?? "";
    if (database.Host != "127.0.0.1" || database.Port != 55432 ||
        !(name.StartsWith("ancient_game_test_phone_", StringComparison.Ordinal) ||
          name.StartsWith("ancient_game_test_http_", StringComparison.Ordinal)))
        throw new InvalidOperationException("PhoneDemo requires a dedicated loopback demo database");
}
var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
dataSourceBuilder.EnableDynamicJson();
var dataSource = dataSourceBuilder.Build();
TraceStartup("data source configured");

builder.Services.AddSingleton<NpgsqlDataSource>(_ => dataSource);
builder.Services.AddDbContext<AncientGameContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>()));

// JWT-сервис
builder.Services.AddScoped<JwtService>();
builder.Services.AddSingleton(TimeProvider.System);

// Аутентификация по JWT
var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Configure Jwt:Key locally");
if (Encoding.UTF8.GetByteCount(jwtKey) < 32 || jwtKey.StartsWith("SET_", StringComparison.Ordinal))
    throw new InvalidOperationException("Jwt:Key must be a non-example secret of at least 32 bytes");
TokenValidationParameters TokenValidation(string audience) => new()
{
    ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
    ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "AncientGameServer",
    ValidAudience = audience,
    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
};
var gameAudience = builder.Configuration["Jwt:Audience"] ?? "AncientGameClient";
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var owner = context.Principal?.FindFirst("playerId")?.Value;
                if (string.IsNullOrWhiteSpace(owner)) { context.Fail("Owner claim missing"); return; }
                var db = context.HttpContext.RequestServices.GetRequiredService<AncientGameContext>();
                var player = await db.Players.AsNoTracking().Where(x => x.Id == owner)
                    .Select(x => new { x.IsActive, x.PendingDeletion, x.DeletionScheduledAt }).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                if (player is null || !player.IsActive || (player.PendingDeletion && player.DeletionScheduledAt <= DateTime.UtcNow))
                    context.Fail("Account unavailable");
            }
        };
        options.TokenValidationParameters = TokenValidation(gameAudience);
    })
    .AddJwtBearer(JwtService.AccountScheme, options =>
    {
        options.TokenValidationParameters = TokenValidation(JwtService.AccountAudience(gameAudience));
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var id = context.Principal?.FindFirst("accountId")?.Value;
                var db = context.HttpContext.RequestServices.GetRequiredService<AncientGameContext>();
                if (id is null || !await db.Set<AncientServer.Models.GameAccount>().AnyAsync(x => x.Id == id, context.HttpContext.RequestAborted))
                    context.Fail("Account unavailable");
            }
        };
    });

var adminPlayerIds = (builder.Configuration.GetSection("AdminPlayerIds").Get<string[]>() ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
builder.Services.AddAuthorization(options => options.AddPolicy("GameAdmin", policy =>
    policy.RequireAuthenticatedUser().RequireAssertion(context => adminPlayerIds.Contains(context.User.FindFirst("playerId")?.Value ?? ""))));
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);
var trustLoopbackProxy = builder.Configuration.GetValue<bool>("ReverseProxy:TrustLoopback");
if (trustLoopbackProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);
    });
}
var authRequestsPerMinute = builder.Configuration.GetValue("RateLimits:AuthRequestsPerMinute", 20);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(authRequestsPerMinute);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        { PermitLimit = authRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
builder.Services.AddControllers();
builder.Services.AddHostedService<WorldTickWorker>();
builder.Services.AddHealthChecks().AddCheck<DatabaseReadiness>("database");
builder.Services.AddEndpointsApiExplorer();

// Swagger с поддержкой JWT
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Введите JWT токен: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

TraceStartup("services registered");
var app = builder.Build();
TraceStartup("host built");

if (trustLoopbackProxy) app.UseForwardedHeaders();

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    context.Response.StatusCode = error is OverflowException ? 409 : 500;
    await context.Response.WriteAsJsonAsync(new { code = error is OverflowException ? "BALANCE_LIMIT" : "SERVER_ERROR", traceId = context.TraceIdentifier });
}));

// Сидер
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AncientGameContext>();
    await WorldSeeder.SeedAsync(context);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapControllers();
app.Run();
