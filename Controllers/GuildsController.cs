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
        var members = await (from member in db.Set<GuildMembership>().AsNoTracking()
            join player in db.Players.AsNoTracking() on member.PlayerId equals player.Id
            where member.GuildId == guild.Id
            orderby player.Level descending, player.Username
            select new { member.PlayerId, member.Role, player.Username, player.Level, player.LastLogin, player.Language })
            .ToListAsync(ct);
        int limit = EstateContent.Provisional.GuildMemberLimit + (int)await EstateCommands.GuildBonusAsync(db, guild.Id, "guild-members", ct);
        var operations = await db.Set<EstateOperation>().AsNoTracking().Where(x => x.Status == "running" &&
            db.Set<GuildMembership>().Any(m => m.PlayerId == x.OwnerId && m.GuildId == guild.Id))
            .Select(x => new { x.Id, x.OwnerId, x.Kind, x.ReadyAtUtc }).ToListAsync(ct);
        var leader = members.SingleOrDefault(m => m.Role == "leader");
        var memberHeroes = await (from hero in db.PlayerHeroes.AsNoTracking()
            join member in db.Set<GuildMembership>().AsNoTracking() on hero.PlayerId equals member.PlayerId
            where member.GuildId == guild.Id
            select hero).ToListAsync(ct);
        var power = memberHeroes.GroupBy(x => x.PlayerId).ToDictionary(g => g.Key, g => g.Sum(GuildActivity.BasePower));
        var roster = members.Select(m => new { m.PlayerId, m.Role, m.Username, m.Level, m.LastLogin, m.Language,
            power = decimal.Round(power.GetValueOrDefault(m.PlayerId)) });
        return Ok(new { guild.Id, guild.Name, guild.Announcement, membership.Role, leader, memberLimit = limit, power = decimal.Round(power.Values.Sum()),
            research = EstateCommands.Deserialize<GuildResearchState>(guild.ResearchJson), members = roster, helpRequests = operations });
    }
    [HttpGet("my/journal")]
    public async Task<IActionResult> Journal([FromQuery] string? category, CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        if (category is not (null or "battle" or "members" or "research")) return BadRequest(new { code = "INVALID_REQUEST" });
        var events = await db.Set<GuildEvent>().AsNoTracking()
            .Where(x => db.Set<GuildMembership>().Any(m => m.PlayerId == owner && m.GuildId == x.GuildId) &&
                (category == null || x.Category == category))
            .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).Take(100)
            .Select(x => new { x.Id, x.Category, x.Text, x.OccurredAtUtc }).ToListAsync(ct);
        return Ok(events);
    }

    [HttpGet("my/tasks")]
    public async Task<IActionResult> Tasks(CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var member = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
        if (member is null) return NotFound(new { code = "MEMBERSHIP_REQUIRED" });
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var tasks = new List<GuildTaskView>();
        foreach (var task in GuildActivity.Tasks) tasks.Add(await GuildActivity.TaskAsync(db, member, task, now, ct));
        return Ok(tasks);
    }

    [HttpGet("my/territories")]
    public async Task<IActionResult> Territories(CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var member = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
        if (member is null) return NotFound(new { code = "MEMBERSHIP_REQUIRED" });
        var player = await db.Players.AsNoTracking().SingleAsync(x => x.Id == owner, ct);
        var territories = db.Cities.AsNoTracking().Where(x => x.CastleOwnerGuildId == member.GuildId);
        var controlled = await territories.CountAsync(ct);
        var permitted = (await db.Continents.AsNoTracking().ToListAsync(ct)).Where(x => WorldAccess.CanEnter(x, player.Level))
            .Select(x => x.Id).ToArray();
        var available = db.Cities.AsNoTracking().Where(x => permitted.Contains(x.ContinentId) && x.CastleOwnerGuildId != member.GuildId);
        var owned = await territories.OrderBy(x => x.Id).Select(x => new { x.Id, x.Name, x.Level, x.ContinentId, x.CenterX, x.CenterZ, x.Buff }).ToListAsync(ct);
        var candidates = await available.OrderBy(x => x.ContinentId != player.ContinentId)
            .ThenBy(x => (x.CenterX - player.CurrentX) * (x.CenterX - player.CurrentX) + (x.CenterZ - player.CurrentZ) * (x.CenterZ - player.CurrentZ))
            .ThenBy(x => x.Id).Take(24).Select(x => new { x.Id, x.Name, x.Level, x.ContinentId, x.CenterX, x.CenterZ, x.Buff }).ToListAsync(ct);
        int limit = 1 + (int)await EstateCommands.GuildBonusAsync(db, member.GuildId, "guild-territory", ct);
        return Ok(new { owned, candidates, controlled, limit });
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
