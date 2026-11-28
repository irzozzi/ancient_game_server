using System.Text.Json.Serialization;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using AncientServer.Services.Combat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class StartMarchRequest
{
    public string SquadId { get; set; } = "";
    public int CityId { get; set; }
    public string Kind { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string CommandId { get; set; } = "";
}

[ApiController, Authorize, Route("api/marches")]
public sealed class MarchesController(AncientGameContext db, TimeProvider? clock = null) : ControllerBase
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string? Owner => User.FindFirst("playerId")?.Value;
    [HttpGet("my")]
    public async Task<IActionResult> My(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        return Ok(await db.Set<March>().AsNoTracking().Where(x => x.OwnerId == Owner)
            .OrderByDescending(x => x.StartedAtUtc).Take(100).ToListAsync(ct));
    }
    [HttpPost]
    public async Task<IActionResult> Start(StartMarchRequest? request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        if (request is null) return BadRequest(new { code = "INVALID_REQUEST" });
        return Reply(await MarchJourney.StartAsync(db, Owner, request.SquadId, request.CityId,
            request.Kind, request.TargetId, request.CommandId, _clock, ct));
    }
    [HttpPost("{id}/advance")]
    public Task<IActionResult> Advance(string id, CancellationToken ct) => Transition(id, false, ct);
    [HttpPost("{id}/recall")]
    public Task<IActionResult> Recall(string id, CancellationToken ct) => Transition(id, true, ct);
    private async Task<IActionResult> Transition(string id, bool recall, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        return Reply(await MarchJourney.AdvanceAsync(db, Owner, id, recall, _clock, ct));
    }
    [HttpPost("{id}/engage")]
    public async Task<IActionResult> Engage(string id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        var march = await db.Set<March>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == Owner, ct);
        if (march is null) return NotFound(new { code = "NOT_FOUND" });
        var reply = await BattleSession.StartAsync(db, Owner, march.Kind, march.TargetId, march.SquadId,
            "march-" + march.Id, _clock, ct, march.Id);
        return reply.Code == "OK" ? Ok(reply.Battle) : Conflict(new { code = reply.Code });
    }
    private IActionResult Reply(MarchReply reply) => reply.Code switch
    {
        "OK" => Ok(reply.March), "NOT_FOUND" => NotFound(new { code = reply.Code }),
        "INVALID_REQUEST" => BadRequest(new { code = reply.Code }), _ => Conflict(new { code = reply.Code })
    };
}
