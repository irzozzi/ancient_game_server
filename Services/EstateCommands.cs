using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal sealed record EstateCommand(string CommandId, string TargetId = "", string Value = "");
internal sealed record EstateReply(string Code, object? Data = null, bool Replayed = false);
internal sealed record EstateOperationSnapshot(string Version, string ProvisionalVersion, int Platinum,
    int Spirit, int Amount, int Level, decimal SpeedBonus, decimal MissingHealthPercent = 0, decimal ProductionBonus = 0);

// CODEX E: each entry point owns a short transaction. Lock order: Player -> Guild.
internal static partial class EstateCommands
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    internal static T Deserialize<T>(string value) => JsonSerializer.Deserialize<T>(value, Json)!;
    private sealed class Rejected(string code) : Exception(code) { public string Code { get; } = code; }
    private static void Require(bool condition, string code) { if (!condition) throw new Rejected(code); }

    public static async Task<EstateReply> ExecuteAsync(AncientGameContext db, string owner, string action,
        EstateCommand request, TimeProvider clock, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(request.CommandId) || request.CommandId.Length > 64 ||
            request.TargetId is null || request.TargetId.Length > 64 || request.Value is null || request.Value.Length > 80)
            return new("INVALID_REQUEST");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            Serialize(new { action, request.TargetId, request.Value })))).ToLowerInvariant();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await GatheringLock.LockPlayerAsync(db, owner);
            var player = await db.Players.SingleOrDefaultAsync(x => x.Id == owner, ct);
            Require(player is not null, "NOT_FOUND");
            var receipt = await db.CommandReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner &&
                x.Scope == "estate.command" && x.CommandId == request.CommandId, ct);
            if (receipt is not null) return receipt.Fingerprint == fingerprint
                ? new("OK", Deserialize<JsonElement>(receipt.ResponseJson), true) : new("COMMAND_REUSED");
            var now = clock.GetUtcNow().UtcDateTime;
            var estate = await db.Estates.Include(x => x.Rooms).SingleOrDefaultAsync(x => x.OwnerId == owner, ct);
            Require(estate is not null, "ESTATE_REQUIRED");
            await MaterializeAsync(db, player!, estate!, now, ct);
            object data = action switch
            {
                "build" => await StartBuildAsync(db, player!, estate!, request, now, ct),
                "claim" => await ClaimAsync(db, player!, estate!, request.TargetId, now, ct),
                "production-claim" => await ClaimProductionAsync(db, player!, estate!, request.TargetId, now, ct),
                "shards" => await StartShardsAsync(db, player!, estate!, request.TargetId, now, ct),
                "heal" => await StartHealAsync(db, player!, estate!, request.TargetId, now, ct),
                "booster-buy" => await BuyBoosterAsync(db, player!, request.Value, ct),
                "boost" => await BoostAsync(db, player!, estate!, request, now, ct),
                "guild-create" or "guild-join" or "guild-leave" or "guild-role" or "guild-transfer" or "research-select" or "research-contribute"
                    => await GuildCommandAsync(db, player!, estate!, action, request, now, ct),
                _ => throw new Rejected("INVALID_ACTION")
            };
            db.CommandReceipts.Add(new CommandReceipt { OwnerId = owner, Scope = "estate.command", CommandId = request.CommandId,
                Fingerprint = fingerprint, ResponseStatus = 200, ResponseJson = Serialize(data), CreatedAtUtc = now });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("OK", data);
        }
        catch (Rejected e)
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return new(e.Code);
        }
        catch (OverflowException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return new("BALANCE_LIMIT");
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public static async Task<EstateReply> ReadAsync(AncientGameContext db, string owner, TimeProvider clock, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockPlayerAsync(db, owner);
        var player = await db.Players.SingleOrDefaultAsync(x => x.Id == owner, ct);
        var estate = await db.Estates.Include(x => x.Rooms).SingleOrDefaultAsync(x => x.OwnerId == owner, ct);
        if (player is null || estate is null) return new("NOT_FOUND");
        var now = clock.GetUtcNow().UtcDateTime;
        await MaterializeAsync(db, player, estate, now, ct);
        await db.SaveChangesAsync(ct);
        var operations = await db.Set<EstateOperation>().AsNoTracking().Where(x => x.OwnerId == owner && x.Status != "claimed").ToListAsync(ct);
        var production = await db.Set<RoomProduction>().AsNoTracking().Where(x => x.OwnerId == owner).ToListAsync(ct);
        var inventory = await db.Set<EstateInventory>().AsNoTracking().Where(x => x.OwnerId == owner).ToListAsync(ct);
        var heroes = await db.PlayerHeroes.AsNoTracking().Where(x => x.PlayerId == owner).ToListAsync(ct);
        var health = await db.Set<HeroCombatHealth>().AsNoTracking().Where(x => heroes.Select(h => h.Id).Contains(x.HeroId)).ToListAsync(ct);
        var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
        Guild? guild = membership is null ? null : await db.Set<Guild>().AsNoTracking().SingleAsync(x => x.Id == membership.GuildId, ct);
        await tx.CommitAsync(ct);
        return new("OK", new
        {
            estate.Id, now, contentVersion = EstateContent.Data.Version, provisional = EstateContent.Provisional,
            wallet = new { player.Platinum, player.SpiritEnergy, player.DonationCoins },
            rooms = estate.Rooms.Select(x => new { x.Id, x.SlotId, x.Kind, x.Level }),
            operations = operations.Select(View), production, inventory,
            heroes = heroes.Select(h => new { h.Id, ratio = health.SingleOrDefault(x => x.HeroId == h.Id) is { } hp ? hp.Health / hp.MaxHealthAtSave : 1m,
                healing = operations.Any(x => x.Kind == "heal" && x.TargetId == h.Id) }),
            guild = guild is null ? null : new { guild.Id, guild.Name, membership!.Role,
                research = Deserialize<GuildResearchState>(guild.ResearchJson) }
        });
    }

    private static object View(EstateOperation x) => new { x.Id, x.Kind, x.TargetId, x.RoomKind, x.TargetLevel,
        x.Status, x.StartedAtUtc, x.ReadyAtUtc, snapshot = Deserialize<EstateOperationSnapshot>(x.SnapshotJson) };
    private static EstateOperationSnapshot Snapshot(int platinum, int spirit, int amount, int level, decimal bonus = 0, decimal missing = 0) =>
        new(EstateContent.Data.Version, EstateContent.Provisional.Version, platinum, spirit, amount, level, bonus, missing);
    private static DateTime Deadline(DateTime now, decimal seconds, decimal bonus) =>
        now.AddTicks(checked((long)decimal.Ceiling(seconds / (1 + bonus) * 1_000_000m) * 10));
    private static int RoomLevel(Estate estate, string kind) => estate.Rooms.Where(x => x.Kind == kind).Select(x => x.Level).DefaultIfEmpty(0).Max();
    private static int Capacity(Estate estate) => RoomLevel(estate, "storage") is > 0 and var level
        ? EstateContent.Level(level).Storage : EstateContent.Provisional.InitialStorageCapacity;

    private static async Task<object> StartBuildAsync(AncientGameContext db, Player player, Estate estate, EstateCommand request, DateTime now, CancellationToken ct)
    {
        Require(request.Value == "", "INVALID_REQUEST");
        var kind = request.TargetId;
        var current = RoomLevel(estate, kind);
        var definition = EstateContent.Data.Buildings.SingleOrDefault(x => x.Kind == kind && x.Level == current + 1);
        Require(definition is not null, "CONTENT_UNAVAILABLE");
        var capital = RoomLevel(estate, "kapishche");
        Require(capital >= definition!.Unlock && (kind == "kapishche" || definition.Level <= capital), "LEVEL_REQUIRED");
        Require(!await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == player.Id && x.Kind == "build" && x.Status != "claimed", ct), "BUILDER_BUSY");
        Require(definition.Requirements.All(x => RoomLevel(estate, x.Kind) >= x.Level), "ROOM_REQUIRED");
        var bonus = await ResearchBonusAsync(db, player.Id, "build-speed", ct);
        var productionBonus = await ResearchBonusAsync(db, player.Id, kind == "platinum-workshop" ? "platinum-rate" : "spirit-rate", ct);
        Require(player.Platinum >= definition.Platinum, "INSUFFICIENT_RESOURCES");
        player.Platinum -= definition.Platinum;
        var operation = new EstateOperation { OwnerId = player.Id, EstateId = estate.Id, Kind = "build", RoomKind = kind,
            TargetId = kind, TargetLevel = current + 1, StartedAtUtc = now, ReadyAtUtc = Deadline(now, definition.Seconds, bonus),
            SnapshotJson = Serialize(Snapshot(definition.Platinum, 0, 0, current + 1, bonus) with { ProductionBonus = productionBonus }) };
        db.Add(operation);
        return View(operation);
    }

    private static async Task<object> ClaimAsync(AncientGameContext db, Player player, Estate estate, string id, DateTime now, CancellationToken ct)
    {
        var operation = await db.Set<EstateOperation>().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == player.Id, ct);
        Require(operation is not null, "NOT_FOUND");
        Require(operation!.Status != "claimed", "ALREADY_CLAIMED");
        Require(operation.Status == "ready", "NOT_READY");
        if (operation.Kind == "shards")
        {
            var wallet = await db.PlayerHeroLevelResources.SingleOrDefaultAsync(x => x.PlayerId == player.Id, ct);
            if (wallet is null) { wallet = new() { PlayerId = player.Id }; db.Add(wallet); }
            wallet.ShardsTier1 = checked(wallet.ShardsTier1 + Deserialize<EstateOperationSnapshot>(operation.SnapshotJson).Amount);
        }
        operation.Status = "claimed";
        return View(operation);
    }

    private static async Task<object> StartShardsAsync(AncientGameContext db, Player player, Estate estate, string roomId, DateTime now, CancellationToken ct)
    {
        var room = estate.Rooms.SingleOrDefault(x => x.Id == roomId && x.Kind == "shard-workshop");
        Require(room is not null, "NOT_FOUND");
        Require(!await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == player.Id && x.Kind == "shards" && x.TargetId == roomId && x.Status != "claimed", ct), "ROOM_BUSY");
        var recipe = EstateContent.Data.Shards.Single(x => x.Level == room!.Level);
        Require(player.SpiritEnergy >= recipe.Spirit, "INSUFFICIENT_RESOURCES");
        player.SpiritEnergy -= recipe.Spirit;
        var operation = new EstateOperation { OwnerId = player.Id, EstateId = estate.Id, Kind = "shards", TargetId = roomId, RoomKind = room!.Kind,
            StartedAtUtc = now, ReadyAtUtc = Deadline(now, recipe.Seconds, recipe.Speed),
            SnapshotJson = Serialize(Snapshot(0, recipe.Spirit, recipe.Amount, room.Level, recipe.Speed)) };
        db.Add(operation);
        return View(operation);
    }

    private static async Task<object> StartHealAsync(AncientGameContext db, Player player, Estate estate, string heroId, DateTime now, CancellationToken ct)
    {
        var hospital = RoomLevel(estate, "hospital");
        Require(hospital > 0, "HOSPITAL_REQUIRED");
        var hero = await db.PlayerHeroes.SingleOrDefaultAsync(x => x.PlayerId == player.Id && x.Id == heroId, ct);
        Require(hero is not null, "NOT_FOUND");
        Require(!await db.Set<Battle>().AnyAsync(x => x.PlayerId == player.Id && x.Active, ct), "BATTLE_ACTIVE");
        var active = await db.Set<EstateOperation>().Where(x => x.OwnerId == player.Id && x.Kind == "heal" && x.Status != "claimed").ToListAsync(ct);
        Require(active.All(x => x.TargetId != heroId), "HERO_HEALING");
        var definition = EstateContent.Level(hospital);
        Require(active.Count < definition.HospitalSlots, "HOSPITAL_FULL");
        var hp = await db.Set<HeroCombatHealth>().SingleOrDefaultAsync(x => x.HeroId == heroId, ct);
        Require(hp is not null && hp.Health < hp.MaxHealthAtSave, "HERO_HEALTHY");
        var missing = 100m * (1 - hp!.Health / hp.MaxHealthAtSave);
        var cost = checked((int)decimal.Ceiling(missing * EstateContent.Provisional.HealSpiritPerMissingPercent));
        Require(player.SpiritEnergy >= cost, "INSUFFICIENT_RESOURCES");
        var bonus = definition.HealSpeed;
        player.SpiritEnergy -= cost;
        db.SquadMembers.RemoveRange(await db.SquadMembers.Where(x => x.PlayerId == player.Id && x.PlayerHeroId == heroId).ToListAsync(ct));
        var operation = new EstateOperation { OwnerId = player.Id, EstateId = estate.Id, Kind = "heal", TargetId = heroId, RoomKind = "hospital",
            StartedAtUtc = now, ReadyAtUtc = Deadline(now, missing * EstateContent.Provisional.HealSecondsPerMissingPercent, bonus),
            SnapshotJson = Serialize(Snapshot(0, cost, 0, hospital, bonus, missing)) };
        db.Add(operation);
        return View(operation);
    }
}
