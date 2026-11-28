using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Controllers;

[ApiController, Authorize, Route("api/guilds")]
public sealed class GuildsController(AncientGameContext db, TimeProvider? clock = null) : ControllerBase
{
    private string? Owner => User.FindFirst("playerId")?.Value;
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        return Ok(await db.Set<Guild>().AsNoTracking().OrderBy(x => x.Name).Take(100)
            .Select(x => new { x.Id, x.Name, members = db.Set<GuildMembership>().Count(m => m.GuildId == x.Id) }).ToListAsync(ct));
    }
    [HttpGet("my")]
    public async Task<IActionResult> My(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == Owner, ct);
        if (membership is null) return NotFound(new { code = "MEMBERSHIP_REQUIRED" });
        var guild = await db.Set<Guild>().AsNoTracking().SingleAsync(x => x.Id == membership.GuildId, ct);
        var members = await db.Set<GuildMembership>().AsNoTracking().Where(x => x.GuildId == guild.Id).ToListAsync(ct);
        var operations = await db.Set<EstateOperation>().AsNoTracking().Where(x => x.Status == "running" &&
            db.Set<GuildMembership>().Any(m => m.PlayerId == x.OwnerId && m.GuildId == guild.Id))
            .Select(x => new { x.Id, x.OwnerId, x.Kind, x.ReadyAtUtc }).ToListAsync(ct);
        return Ok(new { guild.Id, guild.Name, membership.Role, research = EstateCommands.Deserialize<GuildResearchState>(guild.ResearchJson), members, helpRequests = operations });
    }
    [HttpPost("help/{operationId}")]
    public async Task<IActionResult> Help(string operationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        var result = await GuildAssistance.ExecuteAsync(db, Owner, operationId, clock ?? TimeProvider.System, ct);
        return result.Code switch { "OK" => Ok(result), "NOT_FOUND" => NotFound(new { code = result.Code }),
            "INVALID_REQUEST" => BadRequest(new { code = result.Code }), _ => Conflict(new { code = result.Code }) };
    }
}
