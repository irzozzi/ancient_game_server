using AncientServer.Data;
using AncientServer.Services.Combat;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Controllers;

public sealed class StartBattleRequest
{
    public string SquadId { get; set; } = string.Empty;
    public string CommandId { get; set; } = string.Empty;
}

[ApiController, Authorize, Route("api/combat")]
public sealed class CombatController : ControllerBase
{
    private readonly AncientGameContext _db;
    private readonly IHostEnvironment _environment;
    private readonly TimeProvider _clock;
    public CombatController(AncientGameContext db, IHostEnvironment environment, TimeProvider? clock = null)
    { _db = db; _environment = environment; _clock = clock ?? TimeProvider.System; }
    private string? Owner => User.FindFirst("playerId")?.Value;
    private IActionResult? Guard() => string.IsNullOrWhiteSpace(Owner) ? Unauthorized()
        : null;

    [HttpPost("camps/{targetId}/start")]
    public Task<IActionResult> StartCamp(string targetId, [FromBody] StartBattleRequest? request, CancellationToken ct = default) => Start("camp", targetId, request, ct);
    [HttpPost("dungeons/{targetId}/start")]
    public Task<IActionResult> StartDungeon(string targetId, [FromBody] StartBattleRequest? request, CancellationToken ct = default) => Start("dungeon", targetId, request, ct);
    private async Task<IActionResult> Start(string kind, string targetId, StartBattleRequest? request, CancellationToken ct)
    {
        if (Guard() is { } guard) return guard;
        if (!_environment.IsDevelopment()) return Conflict(new { code = "MARCH_REQUIRED" });
        if (request is null) return BadRequest(new { code = "INVALID_REQUEST" });
        return Reply(await BattleSession.StartAsync(_db, Owner!, kind, targetId, request.SquadId, request.CommandId, _clock, ct));
    }
    [HttpGet("my-state")]
    public async Task<IActionResult> MyState(CancellationToken ct = default)
    {
        if (Guard() is { } guard) return guard;
        var activeBattleIds = await _db.Set<Battle>().AsNoTracking()
            .Where(b => (b.PlayerId == Owner || b.DefendingPlayerId == Owner) && b.Active).OrderBy(b => b.StartedAtUtc).Select(b => b.Id).ToListAsync(ct);
        var health = await (from h in _db.Set<HeroCombatHealth>().AsNoTracking()
            join hero in _db.PlayerHeroes.AsNoTracking() on h.HeroId equals hero.Id
            where hero.PlayerId == Owner
            orderby h.HeroId
            select new { h.HeroId, h.Health, h.MaxHealthAtSave,
                canFight = h.Health > h.MaxHealthAtSave * 0.10m && !_db.Set<EstateOperation>().Any(x => x.OwnerId == Owner && x.Kind == "heal" && x.TargetId == h.HeroId && x.Status != "claimed"),
                needsHealing = h.Health < h.MaxHealthAtSave, incapacitated = h.Health == 0m }).ToListAsync(ct);
        var testTokens = await _db.Set<CombatTestWallet>().AsNoTracking()
            .Where(w => w.PlayerId == Owner).Select(w => (long?)w.Tokens).SingleOrDefaultAsync(ct) ?? 0L;
        return Ok(new { isTest = _environment.IsDevelopment(), activeBattleId = activeBattleIds.FirstOrDefault(), activeBattleIds, savedHealth = health, testTokens });
    }
    [HttpGet("battles/{id}")]
    public async Task<IActionResult> Get(string id, CancellationToken ct = default)
    {
        if (Guard() is { } guard) return guard;
        return Reply(await BattleSession.GetAsync(_db, Owner!, id, ct));
    }
    [HttpGet("battles/{id}/timeline")]
    public async Task<IActionResult> Timeline(string id, [FromQuery] int cursor = 0, CancellationToken ct = default)
    {
        if (Guard() is { } guard) return guard;
        var result = await BattleTimelineReader.ReadAsync(_db, Owner!, id, cursor, _clock, ct);
        return result.Code switch { "OK" => Ok(result.Data), "NOT_FOUND" => NotFound(new { code = result.Code }),
            _ => BadRequest(new { code = result.Code }) };
    }
    [HttpPost("battles/{id}/complete")]
    public Task<IActionResult> Complete(string id, CancellationToken ct = default) => Finish(id, false, ct);
    [HttpPost("battles/{id}/cancel")]
    public Task<IActionResult> Cancel(string id, CancellationToken ct = default) => Finish(id, true, ct);
    private async Task<IActionResult> Finish(string id, bool cancel, CancellationToken ct)
    {
        if (Guard() is { } guard) return guard;
        return Reply(await BattleSession.FinishAsync(_db, Owner!, id, cancel, _clock, ct));
    }
    private IActionResult Reply(BattleReply r) => r.Code switch
    {
        "OK" => Ok(r.Battle),
        "NOT_FOUND" => NotFound(new { code = r.Code }),
        "INVALID_REQUEST" => BadRequest(new { code = r.Code }),
        _ => Conflict(new { code = r.Code })
    };
}
