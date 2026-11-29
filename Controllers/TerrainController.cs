using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Controllers;

[ApiController, Authorize, Route("api/terrain")]
public sealed class TerrainController(AncientGameContext db, TimeProvider clock) : ControllerBase
{
    [HttpGet("{cityId:int}")]
    public async Task<IActionResult> Get(int cityId, CancellationToken ct)
    {
        if (User.FindFirst("playerId")?.Value is not { } owner) return Unauthorized();
        var player = await db.Players.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner, ct);
        var center = await db.Cities.AsNoTracking().Where(x => x.Id == cityId)
            .Select(x => new { x.Id, x.ContinentId, x.CenterX, x.CenterZ }).SingleOrDefaultAsync(ct);
        if (player is null || center is null) return NotFound(new { code = "NOT_FOUND" });
        var continent = await db.Continents.AsNoTracking().SingleAsync(x => x.Id == center.ContinentId, ct);
        if (!WorldAccess.CanEnter(continent, player.Level)) return Conflict(new { code = "CONTINENT_LOCKED" });

        var cities = await db.Cities.AsNoTracking().Where(x => x.ContinentId == center.ContinentId)
            .OrderBy(x => (x.CenterX - center.CenterX) * (x.CenterX - center.CenterX) + (x.CenterZ - center.CenterZ) * (x.CenterZ - center.CenterZ))
            .ThenBy(x => x.Id).Take(7).ToListAsync(ct);
        var dungeonIds = cities.SelectMany(x => x.Dungeons).Select(x => x.Id).ToArray();
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var completed = (await db.DungeonCompletions.AsNoTracking()
            .Where(x => x.PlayerId == owner && x.CompletedOn == today && dungeonIds.Contains(x.DungeonId))
            .Select(x => x.DungeonId).ToListAsync(ct)).ToHashSet();
        return Ok(new
        {
            continent = new { continent.Id, continent.Name, continent.Element },
            centerId = center.Id, center.CenterX, center.CenterZ, serverTimeUtc = now,
            cities = cities.Select(c => new
            {
                c.Id, c.Name, c.Level, c.CenterX, c.CenterZ, c.CastleOwnerGuildId, c.Buff,
                settlements = c.Settlements.Select(s => new { s.LocalX, s.LocalZ, own = s.PlayerId == owner }),
                mines = c.Mines.Select(s => new { s.Id, s.Type, s.LocalX, s.LocalZ, s.Amount, s.MaxAmount }),
                camps = c.MobCamps.Select(s => new { s.Id, s.MobType, s.Level, s.LocalX, s.LocalZ,
                    available = s.IsAlive || s.RespawnTime <= now, s.RespawnTime }),
                dungeons = c.Dungeons.Select(s => new { s.Id, s.DungeonType, s.Level, s.LocalX, s.LocalZ, s.MinPlayerLevel,
                    completedToday = completed.Contains(s.Id), available = player.Level >= s.MinPlayerLevel && !completed.Contains(s.Id) })
            })
        });
    }
}
