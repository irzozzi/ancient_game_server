using System.Text.Json.Serialization;
using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class EstateActionRequest
{
    public string CommandId { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string Value { get; set; } = "";
}

[ApiController, Authorize, Route("api/estate")]
public sealed class EstateOperationsController(AncientGameContext db, TimeProvider? clock = null) : ControllerBase
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string? Owner => User.FindFirst("playerId")?.Value;

    [HttpGet("my")]
    public async Task<IActionResult> My(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        return Reply(await EstateCommands.ReadAsync(db, Owner, _clock, ct));
    }

    [HttpPost("commands/{command}")]
    public async Task<IActionResult> Execute([FromRoute(Name = "command")] string action, [FromBody] EstateActionRequest? request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(Owner)) return Unauthorized();
        if (request is null) return BadRequest(new { code = "INVALID_REQUEST" });
        return Reply(await EstateCommands.ExecuteAsync(db, Owner, action,
            new EstateCommand(request.CommandId, request.TargetId, request.Value), _clock, ct));
    }

    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new { content = EstateContent.Data, extras = EstateExtraContent.Data, provisional = EstateContent.Provisional });

    [HttpGet("market")]
    public IActionResult Market() => Ok(new { offers = MarketCatalog.Offers, summons = AdventureContent.Data.Summons });

    private IActionResult Reply(EstateReply result) => result.Code switch
    {
        "OK" => Ok(new { code = result.Code, data = result.Data, replayed = result.Replayed }),
        "NOT_FOUND" => NotFound(new { code = result.Code }),
        "FORBIDDEN" => StatusCode(403, new { code = result.Code }),
        "INVALID_REQUEST" or "INVALID_ACTION" or "INVALID_NAME" or "INVALID_CURRENCY" or "INVALID_BOOSTER" or "INVALID_ROLE"
            => BadRequest(new { code = result.Code }),
        _ => Conflict(new { code = result.Code })
    };
}
