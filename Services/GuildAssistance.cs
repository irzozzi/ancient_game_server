using System.Security.Cryptography;
using System.Text;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

internal sealed record GuildHelpReply(string Code, DateTime? ReadyAtUtc = null, bool Replayed = false);
internal static class GuildAssistance
{
    public static async Task<GuildHelpReply> ExecuteAsync(AncientGameContext db, string helper, string operationId,
        TimeProvider clock, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(helper) || string.IsNullOrWhiteSpace(operationId) || operationId.Length > 32) return new("INVALID_REQUEST");
        var hint = await db.Set<EstateOperation>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == operationId, ct);
        if (hint is null) return new("NOT_FOUND");
        if (hint.OwnerId == helper) return new("SELF_HELP_FORBIDDEN");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Both owners are locked in a single canonical order, including cross-help requests.
        foreach (var id in new[] { helper, hint.OwnerId }.OrderBy(x => x, StringComparer.Ordinal))
            await GatheringLock.LockPlayerAsync(db, id);
        var member = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == helper, ct);
        var recipient = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == hint.OwnerId, ct);
        if (member is null || recipient is null || member.GuildId != recipient.GuildId) return new("NOT_FOUND");
        _ = await db.Set<Guild>().FromSqlInterpolated($"SELECT * FROM \"Guilds\" WHERE \"Id\" = {member.GuildId} FOR UPDATE").SingleAsync(ct);
        // Membership writers also take owner -> guild locks, so it cannot change underneath us.
        const string scope = "guild.help.v1";
        var receipt = await db.CommandReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == helper && x.Scope == scope && x.CommandId == operationId, ct);
        if (receipt is not null) return new("OK", EstateCommands.Deserialize<DateTime>(receipt.ResponseJson), true);
        var operation = await db.Set<EstateOperation>().SingleAsync(x => x.Id == operationId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (operation.Status != "running" || operation.ReadyAtUtc <= now) return new("NOT_RUNNING");
        var hallLevel = await db.Rooms.Where(x => x.EstateId == operation.EstateId && x.Kind == "guild-hall").Select(x => x.Level).FirstOrDefaultAsync(ct);
        var seconds = hallLevel > 0 ? EstateExtraContent.Level(hallLevel).HelpSeconds : CompletionBalance.Data.GuildHelpSeconds;
        var limit = hallLevel > 0 ? EstateExtraContent.Level(hallLevel).HelpLimit : CompletionBalance.Data.GuildHelpLimit;
        if (await db.CommandReceipts.CountAsync(x => x.Scope == scope && x.CommandId == operationId, ct) >= limit) return new("HELP_LIMIT");
        var helpBonus = await EstateCommands.GuildBonusAsync(db, member.GuildId, "guild-help-speed", ct);
        var shortened = operation.ReadyAtUtc.AddSeconds(-seconds * (1d + (double)helpBonus));
        operation.ReadyAtUtc = shortened < now ? now : shortened;
        db.CommandReceipts.Add(new() { OwnerId = helper, Scope = scope, CommandId = operationId,
            Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(operationId))).ToLowerInvariant(),
            ResponseJson = EstateCommands.Serialize(operation.ReadyAtUtc), ResponseStatus = 200, CreatedAtUtc = now });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new("OK", operation.ReadyAtUtc);
    }
}
