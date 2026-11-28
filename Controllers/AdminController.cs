using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminGrantRequest
{
    public string PlayerId { get; set; } = "";
    public string CommandId { get; set; } = "";
    public int Platinum { get; set; }
    public int Spirit { get; set; }
    public int DonationCoins { get; set; }
    public int Badges { get; set; }
}

[ApiController, Authorize(Policy = "GameAdmin"), Route("api/admin")]
public sealed class AdminController(AncientGameContext db) : ControllerBase
{
    [HttpPost("grant")]
    public async Task<IActionResult> Grant(AdminGrantRequest? request, CancellationToken ct)
    {
        var actor = User.FindFirst("playerId")?.Value;
        if (string.IsNullOrWhiteSpace(actor)) return Unauthorized();
        if (request is null || string.IsNullOrWhiteSpace(request.PlayerId) || request.PlayerId.Length > 32 ||
            string.IsNullOrWhiteSpace(request.CommandId) || request.CommandId.Length > 64 ||
            new[] { request.Platinum, request.Spirit, request.DonationCoins, request.Badges }.Any(x => x is < 0 or > 1000000))
            return BadRequest(new { code = "INVALID_REQUEST" });
        string scope = "admin.grant." + actor;
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(EstateCommands.Serialize(request)))).ToLowerInvariant();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockPlayerAsync(db, request.PlayerId);
        var player = await db.Players.SingleOrDefaultAsync(x => x.Id == request.PlayerId, ct);
        if (player is null) return NotFound(new { code = "NOT_FOUND" });
        var prior = await db.CommandReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == request.PlayerId && x.Scope == scope && x.CommandId == request.CommandId, ct);
        if (prior is not null) return prior.Fingerprint == fingerprint ? Ok(new { code = "OK", replayed = true }) : Conflict(new { code = "COMMAND_REUSED" });
        player.Platinum = RewardBalance.Add(player.Platinum, request.Platinum);
        player.SpiritEnergy = RewardBalance.Add(player.SpiritEnergy, request.Spirit);
        player.DonationCoins = RewardBalance.Add(player.DonationCoins, request.DonationCoins);
        var wallet = await db.PlayerHeroLevelResources.SingleOrDefaultAsync(x => x.PlayerId == player.Id, ct);
        if (wallet is null) { wallet = new() { PlayerId = player.Id }; db.Add(wallet); }
        wallet.Badges = RewardBalance.Add(wallet.Badges, request.Badges);
        db.CommandReceipts.Add(new() { OwnerId = player.Id, Scope = scope, CommandId = request.CommandId,
            Fingerprint = fingerprint, ResponseJson = "{\"code\":\"OK\"}", ResponseStatus = 200, CreatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return Ok(new { code = "OK", replayed = false });
    }
}
