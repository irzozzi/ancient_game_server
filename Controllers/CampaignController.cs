using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using AncientServer.Services.Combat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Controllers;

[ApiController, Authorize, Route("api/campaign")]
public sealed class CampaignController(AncientGameContext db, TimeProvider clock) : ControllerBase
{
    private string? Owner => User.FindFirst("playerId")?.Value;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var clears = await db.Set<CampaignClear>().AsNoTracking().Where(x => x.PlayerId == owner)
            .ToDictionaryAsync(x => x.StageId, x => x.BattleId, ct);
        var data = AdventureContent.Data;
        var stages = data.Stages.Select((s, i) => new
        {
            s.Id, s.Chapter, s.Number, s.Power, s.MinLevel, s.MaxLevel, s.Formation,
            reward = new { s.Platinum, s.Spirit, s.Badges },
            unlocked = i == 0 || clears.ContainsKey(data.Stages[i - 1].Id),
            cleared = clears.TryGetValue(s.Id, out var battleId),
            battleId
        });
        var active = await db.Set<Battle>().AsNoTracking().Where(b => b.PlayerId == owner && b.Kind == "campaign" && b.Active)
            .OrderBy(b => b.StartedAtUtc).Select(b => b.Id).FirstOrDefaultAsync(ct);
        return Ok(new { data.Version, stages, activeBattleId = active });
    }

    [HttpPost("stages/{stageId}/start")]
    public async Task<IActionResult> Start(string stageId, [FromBody] StartBattleRequest request, CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var result = await BattleSession.StartAsync(db, owner, "campaign", stageId, request.SquadId, request.CommandId, clock, ct);
        return result.Code switch
        {
            "OK" => Ok(result.Battle),
            "NOT_FOUND" => NotFound(new { code = result.Code }),
            "INVALID_REQUEST" => BadRequest(new { code = result.Code }),
            _ => Conflict(new { code = result.Code })
        };
    }
}
