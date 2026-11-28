using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Controllers;

public sealed class SetGarrisonRequest { public string SquadId { get; set; } = ""; public string[]? SquadIds { get; set; } }

[ApiController, Authorize, Route("api/cities/{cityId:int}/garrison")]
public sealed class GarrisonsController(AncientGameContext db) : ControllerBase
{
    private string? Owner => User.FindFirst("playerId")?.Value;
    [HttpGet]
    public async Task<IActionResult> Get(int cityId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        var garrison = await db.Set<CityGarrison>().AsNoTracking().SingleOrDefaultAsync(x => x.CityId == cityId, ct);
        if (garrison is null) return Ok(new { cityId, selected = false });
        bool absent = await db.Set<March>().AnyAsync(x => x.SquadId == garrison.SquadId && x.Active, ct);
        return Ok(new { cityId, selected = true, garrison.OwnerId, garrison.SquadId, absent });
    }
    [HttpPut]
    public async Task<IActionResult> Set(int cityId, SetGarrisonRequest? request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        if (request is null || request.SquadId is null || request.SquadId.Length > 32) return BadRequest(new { code = "INVALID_REQUEST" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockCityAsync(db, cityId);
        await GatheringLock.LockPlayerAsync(db, Owner);
        var city = await db.Cities.SingleOrDefaultAsync(x => x.Id == cityId, ct);
        var member = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == Owner, ct);
        if (city is null || member is null || member.GuildId != city.CastleOwnerGuildId) return NotFound(new { code = "NOT_FOUND" });
        var squadIds = request.SquadIds ?? (request.SquadId == "" ? Array.Empty<string>() : new[] { request.SquadId });
        if (squadIds.Length > 5 || squadIds.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 32) || squadIds.Distinct().Count() != squadIds.Length)
            return BadRequest(new { code = "INVALID_REQUEST" });
        var roomLevel = await (from room in db.Rooms join estate in db.Estates on room.EstateId equals estate.Id
            where estate.OwnerId == Owner && room.Kind == "garrison" select room.Level).FirstOrDefaultAsync(ct);
        var waveLimit = roomLevel > 0 ? EstateExtraContent.Level(roomLevel).GarrisonWaves : 1;
        if (squadIds.Length > waveLimit) return Conflict(new { code = "GARRISON_WAVE_LIMIT", waveLimit });
        var selected = await db.Set<CityGarrison>().SingleOrDefaultAsync(x => x.CityId == cityId, ct);
        if (selected is not null && selected.OwnerId != Owner && member.Role is not ("leader" or "officer"))
            return StatusCode(403, new { code = "FORBIDDEN" });
        if (await db.Set<Battle>().AnyAsync(x => x.CityId == cityId && x.Kind == "city" && x.Active, ct))
            return Conflict(new { code = "BATTLE_ACTIVE" });
        if (squadIds.Length == 0)
        { if (selected is not null) db.Remove(selected); }
        else
        {
            foreach (var squadId in squadIds)
            {
                if (!await db.Squads.AnyAsync(x => x.Id == squadId && x.PlayerId == Owner, ct)) return NotFound(new { code = "NOT_FOUND" });
                if (!await db.SquadMembers.AnyAsync(x => x.SquadId == squadId && x.PlayerId == Owner, ct)) return Conflict(new { code = "EMPTY_SQUAD" });
            }
            if (selected is null) { selected = new() { CityId = cityId }; db.Add(selected); }
            selected.OwnerId = Owner; selected.SquadId = squadIds[0]; selected.AdditionalSquadIdsJson = System.Text.Json.JsonSerializer.Serialize(squadIds.Skip(1));
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return Ok(new { cityId, squadIds, waveLimit });
    }
}
