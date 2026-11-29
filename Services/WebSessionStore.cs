using System.Net;
using System.Security.Cryptography;
using System.Text;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal sealed class WebSessionStore(AncientGameContext db, TimeProvider clock)
{
    private const string Cookie = "ancient.sid";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private DbSet<WebSession> Sessions => db.Set<WebSession>();
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    internal async Task<WebSession> BeginAsync(HttpContext http, string? accountId, string? playerId,
        DateTime? limit, CancellationToken ct)
    {
        var now = Now;
        var until = now + Lifetime;
        if (limit is { } expires && expires < until) until = expires;
        var existing = CookieHash(http.Request);
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var session = new WebSession { TokenHash = Hash(token), AccountId = accountId, PlayerId = playerId, ExpiresAtUtc = until };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Sessions.Where(s => s.ExpiresAtUtc <= now || s.TokenHash == existing).ExecuteDeleteAsync(ct);
        Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var options = Options(http);
        options.Expires = new DateTimeOffset(until);
        http.Response.Cookies.Append(Cookie, token, options);
        return session;
    }

    internal Task<WebSession?> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        var key = CookieHash(request);
        var now = Now;
        return key is null ? Task.FromResult<WebSession?>(null) :
            Sessions.AsNoTracking().SingleOrDefaultAsync(s => s.TokenHash == key && s.ExpiresAtUtc > now, ct);
    }

    internal async Task SelectAsync(HttpRequest request, string accountId, string? playerId, CancellationToken ct)
    {
        var key = CookieHash(request);
        if (key is null) return;
        var now = Now;
        await Sessions.Where(s => s.TokenHash == key && s.AccountId == accountId && s.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PlayerId, playerId), ct);
    }

    internal async Task EndAsync(HttpContext http, CancellationToken ct)
    {
        var key = CookieHash(http.Request);
        if (key is not null) await Sessions.Where(s => s.TokenHash == key).ExecuteDeleteAsync(ct);
        http.Response.Cookies.Delete(Cookie, Options(http));
    }

    private static string? CookieHash(HttpRequest request) =>
        request.Cookies.TryGetValue(Cookie, out var value) && value.Length == 43 ? Hash(value) : null;

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static CookieOptions Options(HttpContext http)
    {
        var host = http.Request.Host.Host;
        var localHost = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
        var loopback = http.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote) && localHost;
        return new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps || !loopback, SameSite = SameSiteMode.Strict,
            Path = "/api/session", IsEssential = true };
    }
}
