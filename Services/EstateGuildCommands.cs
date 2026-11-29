using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal static partial class EstateCommands
{
    internal static async Task LockGuildAsync(AncientGameContext db, string id, CancellationToken ct) =>
        _ = await db.Set<Guild>().FromSqlInterpolated($"SELECT * FROM \"Guilds\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync(ct);

    private static async Task<object> GuildCommandAsync(AncientGameContext db, Player player, Estate estate,
        string action, EstateCommand request, DateTime now, CancellationToken ct)
    {
        var membership = await db.Set<GuildMembership>().SingleOrDefaultAsync(x => x.PlayerId == player.Id, ct);
        if (action == "guild-create")
        {
            Require(membership is null, "ALREADY_MEMBER");
            Require(RoomLevel(estate, "guild-hall") > 0, "GUILD_HALL_REQUIRED");
            var name = request.Value.Trim();
            Require(name.Length is >= 3 and <= 40 && !name.Any(char.IsControl), "INVALID_NAME");
            Require(player.Platinum >= EstateContent.Provisional.GuildCreationPlatinum, "INSUFFICIENT_RESOURCES");
            var guild = new Guild { Name = name, CreatedAtUtc = now };
            guild.ResearchJson = Serialize(new GuildResearchState(guild.Id, null,
                Array.Empty<GuildResearchProgress>(), Array.Empty<GuildResearchReceipt>()));
            db.Add(guild);
            db.Add(new GuildMembership { PlayerId = player.Id, GuildId = guild.Id, Role = "leader", JoinedAtUtc = now });
            GuildActivity.Log(db, guild.Id, "members", $"{player.Username} основывает гильдию", now);
            player.Platinum -= EstateContent.Provisional.GuildCreationPlatinum;
            player.GuildId = guild.Id;
            return new { guild.Id, guild.Name, role = "leader" };
        }
        if (action == "guild-join")
        {
            Require(membership is null, "ALREADY_MEMBER");
            Require(RoomLevel(estate, "guild-hall") > 0, "GUILD_HALL_REQUIRED");
            await LockGuildAsync(db, request.TargetId, ct);
            Require(await db.Set<Guild>().AnyAsync(x => x.Id == request.TargetId, ct), "NOT_FOUND");
            Require(await db.Set<GuildMembership>().CountAsync(x => x.GuildId == request.TargetId, ct) < EstateContent.Provisional.GuildMemberLimit + await GuildBonusAsync(db, request.TargetId, "guild-members", ct), "GUILD_FULL");
            db.Add(new GuildMembership { PlayerId = player.Id, GuildId = request.TargetId, JoinedAtUtc = now });
            GuildActivity.Log(db, request.TargetId, "members", $"{player.Username} вступает в гильдию", now);
            player.GuildId = request.TargetId;
            return new { guildId = request.TargetId, role = "member" };
        }
        Require(membership is not null, "MEMBERSHIP_REQUIRED");
        await LockGuildAsync(db, membership!.GuildId, ct);
        var current = await db.Set<Guild>().SingleAsync(x => x.Id == membership.GuildId, ct);
        // Role changes, joins, departures and contributions share this guild lock.
        await db.Entry(membership).ReloadAsync(ct);
        if (action == "guild-leave")
        {
            var count = await db.Set<GuildMembership>().CountAsync(x => x.GuildId == current.Id, ct);
            Require(membership.Role != "leader" || count == 1, "TRANSFER_LEADERSHIP_FIRST");
            db.Remove(membership);
            player.GuildId = "";
            if (count == 1) db.Remove(current);
            else GuildActivity.Log(db, current.Id, "members", $"{player.Username} покидает гильдию", now);
            return new { left = true };
        }
        if (action is "guild-role" or "guild-transfer")
        {
            Require(membership.Role == "leader", "FORBIDDEN");
            Require(request.TargetId != player.Id, "INVALID_REQUEST");
            var target = await db.Set<GuildMembership>().SingleOrDefaultAsync(x => x.PlayerId == request.TargetId && x.GuildId == current.Id, ct);
            Require(target is not null, "NOT_FOUND");
            if (action == "guild-transfer")
            {
                membership.Role = "officer";
                // Release the unique leader key before acquiring it, within the SAME transaction.
                await db.SaveChangesAsync(ct);
                target!.Role = "leader";
            }
            else
            {
                Require(request.Value is "member" or "officer", "INVALID_ROLE");
                target!.Role = request.Value;
            }
            var name = await db.Players.Where(x => x.Id == target!.PlayerId).Select(x => x.Username).SingleAsync(ct);
            var role = target!.Role == "leader" ? "лидер" : target.Role == "officer" ? "офицер" : "участник";
            GuildActivity.Log(db, current.Id, "members", $"{player.Username} меняет роль {name} на «{role}»", now);
            return new { target.PlayerId, target.Role };
        }
        if (action == "guild-announcement")
        {
            Require(membership.Role is "leader" or "officer", "FORBIDDEN");
            Require(!request.Value.Any(char.IsControl), "INVALID_REQUEST");
            current.Announcement = request.Value.Trim();
            return new { current.Announcement };
        }
        if (action == "guild-task-claim")
        {
            var task = GuildActivity.Tasks.SingleOrDefault(x => x.Id == request.TargetId);
            Require(task is not null, "NOT_FOUND");
            var progress = await GuildActivity.TaskAsync(db, membership, task!, now, ct);
            Require(!progress.Claimed, "TASK_CLAIMED");
            Require(progress.Progress >= progress.Goal, "TASK_INCOMPLETE");
            player.DonationCoins = checked(player.DonationCoins + task!.Donation);
            var payload = new { task.Id, task.Donation };
            db.CommandReceipts.Add(new CommandReceipt { OwnerId = player.Id, Scope = GuildActivity.ClaimScope,
                CommandId = GuildActivity.ClaimId(task.Id, now), Fingerprint = new string('0', 64),
                ResponseJson = Serialize(payload), CreatedAtUtc = now, ResponseStatus = 200 });
            return payload;
        }
        var state = Deserialize<GuildResearchState>(current.ResearchJson);
        if (action == "research-select")
        {
            Require(EstateExtraContent.Data.Research.All(x => x.Id != request.TargetId || x.Enabled), "CONTENT_UNAVAILABLE");
            Require(membership.Role is "leader" or "officer", "FORBIDDEN");
            var result = GuildResearchDomain.Select(state, EstateContent.ResearchDefinitions, request.TargetId);
            Require(result.Success, result.Code);
            current.ResearchJson = Serialize(result.State);
            var name = EstateExtraContent.Data.Research.SingleOrDefault(x => x.Id == request.TargetId)?.Name ?? request.TargetId;
            GuildActivity.Log(db, current.Id, "research", $"{player.Username} начинает исследование «{name}»", now);
            return new { current.Id, research = result.State };
        }
        Require(action == "research-contribute", "INVALID_ACTION");
        Require(request.Value is "platinum" or "donation", "INVALID_CURRENCY");
        Require(request.Value == "platinum" ? player.Platinum >= 250 : player.DonationCoins >= 10, "INSUFFICIENT_RESOURCES");
        Require(EstateExtraContent.Data.Research.All(x => x.Id != request.TargetId || x.Enabled), "CONTENT_UNAVAILABLE");
        var contribution = GuildResearchDomain.Contribute(state, EstateContent.ResearchDefinitions, player.Id, request.CommandId, request.TargetId);
        Require(contribution.Success, contribution.Code);
        if (request.Value == "platinum") player.Platinum -= 250;
        else player.DonationCoins -= 10;
        // Persistent receipts belong to CommandReceipts (including payment fingerprint), not to a growing JSON array.
        var updated = contribution.State with { Receipts = Array.Empty<GuildResearchReceipt>() };
        current.ResearchJson = Serialize(updated);
        var previousLevel = state.Progress.SingleOrDefault(x => x.NodeId == request.TargetId)?.Level ?? 0;
        var updatedLevel = updated.Progress.SingleOrDefault(x => x.NodeId == request.TargetId)?.Level ?? 0;
        if (previousLevel != updatedLevel)
        {
            var name = EstateExtraContent.Data.Research.SingleOrDefault(x => x.Id == request.TargetId)?.Name ?? request.TargetId;
            GuildActivity.Log(db, current.Id, "research", $"Исследование «{name}» достигло уровня {updatedLevel}", now);
        }
        return new { current.Id, research = updated, paidCurrency = request.Value, point = 1 };
    }

    internal static async Task<decimal> ResearchBonusAsync(AncientGameContext db, string owner, string effect, CancellationToken ct)
    {
        var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
        if (membership is null) return 0;
        var guild = await db.Set<Guild>().AsNoTracking().SingleAsync(x => x.Id == membership.GuildId, ct);
        return Bonus(guild, effect);
    }
    internal static async Task<decimal> GuildBonusAsync(AncientGameContext db, string guildId, string effect, CancellationToken ct)
    {
        var guild = await db.Set<Guild>().AsNoTracking().SingleAsync(x => x.Id == guildId, ct);
        return Bonus(guild, effect);
    }
    private static decimal Bonus(Guild guild, string effect)
    {
        if (string.IsNullOrWhiteSpace(guild.ResearchJson)) return 0;
        var state = Deserialize<GuildResearchState>(guild.ResearchJson);
        return EstateExtraContent.Data.Research.Where(x => x.Effect == effect && x.Enabled).Sum(definition =>
        {
            var level = state.Progress.SingleOrDefault(x => x.NodeId == definition.Id)?.Level ?? 0;
            return level == 0 ? 0 : definition.Bonuses[level - 1];
        });
    }
}
