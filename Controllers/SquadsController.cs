using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Controllers;

public sealed class SetSquadMemberRequest
{
    public string HeroId { get; set; } = string.Empty;
}

[ApiController, Route("api/squads"), Authorize]
public sealed class SquadsController : ControllerBase
{
    private readonly AncientGameContext _db;
    public SquadsController(AncientGameContext db) => _db = db;
    private string? Owner => User.FindFirst("playerId")?.Value;

    [HttpGet("my")]
    public async Task<IActionResult> GetMySquads(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        var squads = await _db.Squads.AsNoTracking().Where(s => s.PlayerId == Owner)
            .OrderBy(s => s.Id).Select(s => new { s.Id }).ToListAsync(ct);
        var members = await _db.SquadMembers.AsNoTracking().Where(m => m.PlayerId == Owner)
            .OrderBy(m => m.Position).Select(m => new { m.SquadId, m.Position, heroId = m.PlayerHeroId })
            .ToListAsync(ct);
        return Ok(new { squads = squads.Select(s => new { s.Id, capacity = SquadRoster.Capacity,
            members = members.Where(m => m.SquadId == s.Id).Select(m => new { m.Position, m.heroId }) }) });
    }

    [HttpPut("{squadId}/members/{position:int}")]
    public Task<IActionResult> SetMember(string squadId, int position,
        [FromBody] SetSquadMemberRequest? request, CancellationToken ct = default) =>
        Change(squadId, position, request?.HeroId, remove: false, ct);

    [HttpDelete("{squadId}/members/{position:int}")]
    public Task<IActionResult> RemoveMember(string squadId, int position, CancellationToken ct = default) =>
        Change(squadId, position, null, remove: true, ct);

    private async Task<IActionResult> Change(string squadId, int position, string? heroId,
        bool remove, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        if (!remove && string.IsNullOrWhiteSpace(heroId))
            return BadRequest(new { code = "HERO_ID_REQUIRED" });
        var result = await SquadRoster.SetAsync(_db, Owner, squadId, position, heroId, ct);
        return result switch
        {
            RosterStatus.Success => NoContent(),
            RosterStatus.InvalidPosition => BadRequest(new { code = "POSITION_INVALID", capacity = SquadRoster.Capacity }),
            RosterStatus.MarchActive => Conflict(new { code = "MARCH_ACTIVE" }),
            RosterStatus.BattleActive => Conflict(new { code = "BATTLE_ACTIVE" }),
            RosterStatus.HeroHealing => Conflict(new { code = "HERO_HEALING" }),
            RosterStatus.HeroAlreadyAssigned => Conflict(new { code = "HERO_ALREADY_ASSIGNED" }),
            _ => NotFound(new { code = "NOT_FOUND" })
        };
    }
}
