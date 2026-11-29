using System.Text;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AncientServer.Controllers;

[ApiController, Route("api/session")]
public sealed class SessionsController(AncientGameContext db, JwtService jwt, TimeProvider clock) : ControllerBase
{
    private const int CharacterLimit = 8;
    private string? AccountId => User.FindFirst("accountId")?.Value;
    private DbSet<GameAccount> Accounts => db.Set<GameAccount>();
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public sealed record Credentials(string? Login, string? Password);
    public sealed record CharacterRequest(string? Name, int ContinentId, int CityId, string? CommandId);

    [HttpPost("register"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(Credentials credentials, CancellationToken ct)
    {
        var login = credentials.Login?.Trim();
        if (!ValidName(login) || !ValidPassword(credentials.Password, registration: true))
            return BadRequest(new { code = "INVALID_CREDENTIALS" });
        string key = AccountNames.Key(login!);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AccountNames.LockAsync(db, key, ct);
        if (await Accounts.AnyAsync(a => a.LoginKey == key, ct) ||
            await db.Players.AnyAsync(p => p.Username.ToLower() == key, ct))
            return Conflict(new { code = "LOGIN_TAKEN" });

        var account = new GameAccount { Login = login!, LoginKey = key, PasswordHash = PasswordService.HashPassword(credentials.Password!) };
        Accounts.Add(account);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(AccountSession(account));
    }

    [HttpPost("login"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(Credentials credentials, CancellationToken ct)
    {
        var login = credentials.Login?.Trim();
        if (string.IsNullOrEmpty(login) || login.Length > 20 || !ValidPassword(credentials.Password, registration: false))
            return Unauthorized(new { code = "BAD_CREDENTIALS" });
        var key = AccountNames.Key(login);
        var account = await Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.LoginKey == key, ct);
        if (account is not null)
            return PasswordService.VerifyPassword(credentials.Password!, account.PasswordHash)
                ? Ok(AccountSession(account)) : Unauthorized(new { code = "BAD_CREDENTIALS" });

        // A legacy Unity player's first successful sign-in links the same game profile.
        // No profile ID, wallet or progress is moved or regenerated.
        var legacy = await db.Players.AsNoTracking().FirstOrDefaultAsync(p => p.Username.ToLower() == key, ct);
        if (legacy is null || !Playable(legacy, Now) || !PasswordService.VerifyPassword(credentials.Password!, legacy.PasswordHash))
            return Unauthorized(new { code = "BAD_CREDENTIALS" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AccountNames.LockAsync(db, key, ct);
        account = await Accounts.SingleOrDefaultAsync(a => a.LoginKey == key, ct);
        if (account is not null)
            return PasswordService.VerifyPassword(credentials.Password!, account.PasswordHash)
                ? Ok(AccountSession(account)) : Unauthorized(new { code = "BAD_CREDENTIALS" });

        await GatheringLock.LockPlayerAsync(db, legacy.Id);
        var player = await db.Players.SingleAsync(p => p.Id == legacy.Id, ct);
        if (player.AccountId is not null || player.PasswordHash != legacy.PasswordHash || !Playable(player, Now))
            return Unauthorized(new { code = "BAD_CREDENTIALS" });
        account = new() { Login = player.Username, LoginKey = key, PasswordHash = player.PasswordHash };
        Accounts.Add(account);
        player.AccountId = account.Id;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(AccountSession(account));
    }

    [HttpGet("characters"), Authorize(AuthenticationSchemes = JwtService.AccountScheme)]
    public async Task<IActionResult> Characters(CancellationToken ct)
    {
        var now = Now;
        var characters = await (from player in db.Players.AsNoTracking()
                                where player.AccountId == AccountId && player.IsActive &&
                                    (!player.PendingDeletion || player.DeletionScheduledAt > now)
                                join continent in db.Continents on player.ContinentId equals continent.Id into continents
                                from continent in continents.DefaultIfEmpty()
                                orderby player.LastLogin descending, player.Id
                                select new
                                {
                                    player.Id, player.Username, player.Level, player.ContinentId,
                                    CityId = player.CityId > 0 ? (int?)player.CityId : null,
                                    continent = continent == null ? null : continent.Name
                                }).ToListAsync(ct);
        var account = await Accounts.AsNoTracking().SingleAsync(a => a.Id == AccountId, ct);
        return Ok(new { account.Login, characters, limit = CharacterLimit });
    }

    [HttpPost("characters/{id}/select"), Authorize(AuthenticationSchemes = JwtService.AccountScheme)]
    public async Task<IActionResult> Select(string id, CancellationToken ct)
    {
        var player = await db.Players.SingleOrDefaultAsync(p => p.Id == id && p.AccountId == AccountId, ct);
        if (player is null || !Playable(player, Now)) return NotFound(new { code = "NOT_FOUND" });
        player.LastLogin = Now;
        await db.SaveChangesAsync(ct);
        return Ok(GameSession(player));
    }

    [HttpPost("characters"), Authorize(AuthenticationSchemes = JwtService.AccountScheme)]
    public async Task<IActionResult> Create(CharacterRequest request, CancellationToken ct)
    {
        string? name = request.Name?.Trim();
        if (!ValidName(name) || request.CityId <= 0 || request.ContinentId <= 0 ||
            string.IsNullOrWhiteSpace(request.CommandId) || request.CommandId.Length > 64)
            return BadRequest(new { code = "INVALID_REQUEST" });
        var id = AccountId!;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Each account serializes creation, including the limit and command replay.
        var account = await Accounts.FromSqlInterpolated($"SELECT * FROM \"GameAccounts\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (account is null) return Unauthorized();
        var existing = await db.Players.AsNoTracking().SingleOrDefaultAsync(p => p.AccountId == id && p.CreationCommand == request.CommandId, ct);
        if (existing is not null)
        {
            if (existing.Username != name || existing.ContinentId != request.ContinentId || existing.CityId != request.CityId)
                return Conflict(new { code = "COMMAND_REUSED" });
            return Playable(existing, Now) ? Ok(GameSession(existing)) : NotFound(new { code = "NOT_FOUND" });
        }
        if (await db.Players.CountAsync(p => p.AccountId == id, ct) >= CharacterLimit)
            return Conflict(new { code = "CHARACTER_LIMIT" });
        await GatheringLock.LockCityAsync(db, request.CityId);
        await GatheringLock.LockContinentAsync(db, request.ContinentId);
        var city = await db.Cities.FindAsync([request.CityId], ct);
        var continent = await db.Continents.FindAsync([request.ContinentId], ct);
        if (city is null || continent is null || city.ContinentId != continent.Id)
            return NotFound(new { code = "NOT_FOUND" });
        if (!WorldAccess.CanEnter(continent, 1)) return Conflict(new { code = "CONTINENT_LOCKED" });
        if (city.Level != 1 || city.Settlements.Count >= City.SettlementCapacity || continent.CurrentPlayers >= continent.MaxPlayers)
            return Conflict(new { code = "CITY_UNAVAILABLE" });

        string nameKey = AccountNames.Key(name!);
        await AccountNames.LockAsync(db, nameKey, ct);
        if (await db.Players.AnyAsync(p => p.Username.ToLower() == nameKey, ct) ||
            await Accounts.AnyAsync(a => a.Id != id && a.LoginKey == nameKey, ct))
            return Conflict(new { code = "CHARACTER_NAME_TAKEN" });

        var player = new Player { Username = name!, AccountId = id, CreationCommand = request.CommandId, CreatedAt = Now, IsActive = true };
        if (!SettlementPlacement.Place(player, city, continent, Now))
            return Conflict(new { code = "CITY_UNAVAILABLE" });
        db.Players.Add(player);
        db.Entry(city).Property(c => c.Settlements).IsModified = true;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { code = "CHARACTER_NAME_TAKEN" });
        }

        var provision = await EstateProvisioning.ProvisionAsync(db, player.Id, "settlement-start-v1", clock, ct);
        if (provision.Code != "OK") return Conflict(new { code = provision.Code });
        await tx.CommitAsync(ct);
        return Ok(GameSession(player));
    }

    private object AccountSession(GameAccount account) => new { accountToken = jwt.GenerateAccountToken(account), account.Login };
    private object GameSession(Player player) => new { token = jwt.GenerateToken(player), playerId = player.Id, player.Username };

    private static bool ValidName(string? name) => name is { Length: >= 3 and <= 20 } &&
        name.Any(char.IsLetterOrDigit) && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-' or '.');
    private static bool ValidPassword(string? password, bool registration) => password is not null &&
        password.Length >= (registration ? 6 : 1) && Encoding.UTF8.GetByteCount(password) <= 72;
    private static bool Playable(Player player, DateTime now) => player.IsActive &&
        (!player.PendingDeletion || player.DeletionScheduledAt > now);
}
