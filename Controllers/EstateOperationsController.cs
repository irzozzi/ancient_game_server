using System.Text.Json.Serialization;
using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class EstateActionRequest
{
    public string CommandId { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string Value { get; set; } = "";
}

[ApiController, Authorize, Route("api/estate")]
public sealed class EstateOperationsController(AncientGameContext db, TimeProvider? clock = null, IHostEnvironment? environment = null) : ControllerBase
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
            new EstateCommand(request.CommandId, request.TargetId, request.Value), _clock, ct, Storefront.DemoCheckout(environment, HttpContext)));
    }

    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new { content = EstateContent.Data, extras = EstateExtraContent.Data, provisional = EstateContent.Provisional });

    [HttpGet("market")]
    public IActionResult Market() => Ok(new { offers = MarketCatalog.Offers, summons = AdventureContent.Data.Summons });

    [HttpGet("storefront")]
    public async Task<IActionResult> Store(CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var now = _clock.GetUtcNow().UtcDateTime;
        var id = Storefront.GiftId(now);
        bool claimed = await db.CommandReceipts.AnyAsync(r => r.OwnerId == owner && r.Scope == Storefront.GiftScope && r.CommandId == id, ct);
        return Ok(new
        {
            Storefront.Data.Version, Storefront.Data.Packs, demoCheckout = Storefront.DemoCheckout(environment, HttpContext),
            dailyGift = new { reward = Storefront.Data.Gift, claimed, resetsAtUtc = now.Date.AddDays(1) }
        });
    }

    [HttpGet("guide")]
    public async Task<IActionResult> Guide(CancellationToken ct)
    {
        if (Owner is not { } owner) return Unauthorized();
        var rooms = await (from room in db.Rooms.AsNoTracking()
            join estate in db.Estates on room.EstateId equals estate.Id
            where estate.OwnerId == owner
            select new { room.Kind, room.Level }).GroupBy(x => x.Kind)
            .Select(g => new { Kind = g.Key, Level = g.Max(x => x.Level) }).ToDictionaryAsync(x => x.Kind, x => x.Level, ct);
        var receipts = (await db.CommandReceipts.Where(r => r.OwnerId == owner && r.Scope == EstateGuide.Scope)
            .Select(r => r.CommandId).ToListAsync(ct)).ToHashSet();
        return Ok(new { steps = EstateGuide.Steps.Select(step => new
        {
            step.Id, step.Name, step.Room, step.Level, step.Tip, step.Reward, current = rooms.GetValueOrDefault(step.Room),
            claimed = receipts.Contains(step.Id)
        }) });
    }

    private IActionResult Reply(EstateReply result) => result.Code switch
    {
        "OK" => Ok(new { code = result.Code, data = result.Data, replayed = result.Replayed }),
        "NOT_FOUND" => NotFound(new { code = result.Code }),
        "FORBIDDEN" or "PAYMENTS_UNAVAILABLE" => StatusCode(403, new { code = result.Code }),
        "INVALID_REQUEST" or "INVALID_ACTION" or "INVALID_NAME" or "INVALID_CURRENCY" or "INVALID_BOOSTER" or "INVALID_ROLE"
            => BadRequest(new { code = result.Code }),
        _ => Conflict(new { code = result.Code })
    };
}
