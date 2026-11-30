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

[ApiController, Route("api/session"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SessionsController(AncientGameContext db, JwtService jwt, TimeProvider clock, IHostEnvironment environment) : ControllerBase
{
    private const int CharacterLimit = 8;
    private readonly WebSessionStore _web = new(db, clock, environment);
    private string? AccountId => User.FindFirst("accountId")?.Value;
    private DbSet<GameAccount> Accounts => db.Set<GameAccount>();
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public sealed record Credentials(string? Login, string? Password, bool RememberWeb = false);
    public sealed record ExistingSelection(string? PlayerId);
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
        return await SignedInAsync(account, credentials.RememberWeb, ct);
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
                ? await SignedInAsync(account, credentials.RememberWeb, ct) : Unauthorized(new { code = "BAD_CREDENTIALS" });

        // A legacy Unity player's first successful sign-in links the same game profile.
        // No profile ID, wallet or progress is moved or regenerated.
        var legacy = await db.Players.AsNoTracking().FirstOrDefaultAsync(p => p.Username.ToLower() == key, ct);
        if (legacy is null || !Playable(legacy, Now) || !PasswordService.VerifyPassword(credentials.Password!, legacy.PasswordHash))
            return Unauthorized(new { code = "BAD_CREDENTIALS" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AccountNames.LockAsync(db, key, ct);
        account = await Accounts.SingleOrDefaultAsync(a => a.LoginKey == key, ct);
        if (account is not null)
        {
            await tx.CommitAsync(ct);
            return PasswordService.VerifyPassword(credentials.Password!, account.PasswordHash)
                ? await SignedInAsync(account, credentials.RememberWeb, ct) : Unauthorized(new { code = "BAD_CREDENTIALS" });
        }

        await GatheringLock.LockPlayerAsync(db, legacy.Id);
        var player = await db.Players.SingleAsync(p => p.Id == legacy.Id, ct);
        if (player.AccountId is not null || player.PasswordHash != legacy.PasswordHash || !Playable(player, Now))
            return Unauthorized(new { code = "BAD_CREDENTIALS" });
        account = new() { Login = player.Username, LoginKey = key, PasswordHash = player.PasswordHash };
        Accounts.Add(account);
        player.AccountId = account.Id;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await SignedInAsync(account, credentials.RememberWeb, ct);
    }

    [HttpGet("web")]
    public async Task<IActionResult> Restore(CancellationToken ct)
    {
        var session = await _web.ReadAsync(Request, ct);
        if (session is null) return Unauthorized();
        var account = session.AccountId is not { } accountId ? null :
            await Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        var player = await FindPlayableAsync(session.PlayerId, ct);
        if (player is not null && session.AccountId is not null && player.AccountId != session.AccountId) player = null;
        if (account is null && player is null) return Unauthorized();
        return Ok(WebView(account, player, session.ExpiresAtUtc));
    }

    [HttpPost("web/remember-player"), Authorize]
    public async Task<IActionResult> RememberPlayer(CancellationToken ct)
    {
        var limit = ExistingTokenExpiry();
        var player = await FindPlayableAsync(User.FindFirst("playerId")?.Value, ct);
        if (limit is null || player is null) return Unauthorized();
        // A player token may restore this player only, with the original expiry.
        await _web.BeginAsync(HttpContext, null, player.Id, limit.Value, ct);
        return Ok(WebView(null, player, limit));
    }

    [HttpPost("web/remember-account"), Authorize(AuthenticationSchemes = JwtService.AccountScheme)]
    public async Task<IActionResult> RememberAccount(ExistingSelection selection, CancellationToken ct)
    {
        var limit = ExistingTokenExpiry();
        var account = await Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == AccountId, ct);
        if (limit is null || account is null) return Unauthorized();
        var player = await FindPlayableAsync(selection.PlayerId, ct);
        if (player?.AccountId != account.Id) player = null;
        await _web.BeginAsync(HttpContext, account.Id, player?.Id, limit.Value, ct);
        return Ok(WebView(account, player, limit));
    }

    [HttpPost("web/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await _web.EndAsync(HttpContext, ct);
        return NoContent();
    }

    [HttpPost("characters/leave"), Authorize(AuthenticationSchemes = JwtService.AccountScheme)]
    public async Task<IActionResult> LeaveCharacter(CancellationToken ct)
    {
        await _web.SelectAsync(Request, AccountId!, null, ct);
        return NoContent();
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
        await _web.SelectAsync(Request, AccountId!, player.Id, ct);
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
            if (!Playable(existing, Now)) return NotFound(new { code = "NOT_FOUND" });
            await tx.CommitAsync(ct);
            await _web.SelectAsync(Request, id, existing.Id, ct);
            return Ok(GameSession(existing));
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
        await _web.SelectAsync(Request, id, player.Id, ct);
        return Ok(GameSession(player));
    }

    private async Task<IActionResult> SignedInAsync(GameAccount account, bool remember, CancellationToken ct)
    {
        if (!remember) return Ok(new { accountToken = jwt.GenerateAccountToken(account), account.Login });
        var now = Now;
        var choices = await db.Players.AsNoTracking().Where(x => x.AccountId == account.Id && x.IsActive &&
            (!x.PendingDeletion || x.DeletionScheduledAt > now)).Take(2).ToListAsync(ct);
        var player = choices.Count == 1 ? choices[0] : null;
        var web = await _web.BeginAsync(HttpContext, account.Id, player?.Id, null, ct);
        return Ok(WebView(account, player, web.ExpiresAtUtc));
    }

    private Task<Player?> FindPlayableAsync(string? id, CancellationToken ct)
    {
        var now = Now;
        return id is null ? Task.FromResult<Player?>(null) : db.Players.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == id && x.IsActive && (!x.PendingDeletion || x.DeletionScheduledAt > now), ct);
    }

    private DateTime? ExistingTokenExpiry()
    {
        if (!long.TryParse(User.FindFirst("exp")?.Value, out var seconds) || seconds is <= 0 or > 253402300799L)
            return null;
        var limit = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        return limit > Now ? limit : null;
    }

    private object WebView(GameAccount? account, Player? player, DateTime? limit) => new
    {
        accountToken = account is null ? null : jwt.GenerateAccountToken(account, limit),
        login = account?.Login,
        game = player is null ? null : GameSession(player, limit)
    };

    private object GameSession(Player player, DateTime? limit = null) =>
        new { token = jwt.GenerateToken(player, limit), playerId = player.Id, player.Username };

    private static bool ValidName(string? name) => name is { Length: >= 3 and <= 20 } &&
        name.Any(char.IsLetterOrDigit) && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-' or '.');
    private static bool ValidPassword(string? password, bool registration) => password is not null &&
        password.Length >= (registration ? 6 : 1) && Encoding.UTF8.GetByteCount(password) <= 72;
    private static bool Playable(Player player, DateTime now) => player.IsActive &&
        (!player.PendingDeletion || player.DeletionScheduledAt > now);
}
