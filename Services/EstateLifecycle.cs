using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal static partial class EstateCommands
{
    private static readonly IReadOnlyDictionary<string, (int Seconds, int Coins)> Boosters =
        new Dictionary<string, (int, int)> { ["1m"] = (60, 5), ["5m"] = (300, 10), ["15m"] = (900, 25),
            ["30m"] = (1800, 40), ["1h"] = (3600, 75), ["2h"] = (7200, 120), ["8h"] = (28800, 400),
            ["1d"] = (86400, 1200), ["3d"] = (259200, 3600), ["7d"] = (604800, 7000) };

    private static async Task MaterializeAsync(AncientGameContext db, Player player, Estate estate, DateTime now, CancellationToken ct)
    {
        await MaterializeFaithAsync(db, player, estate, now, ct);
        var operations = await db.Set<EstateOperation>().Where(x => x.OwnerId == player.Id && x.Status == "running").ToListAsync(ct);
        foreach (var operation in operations.Where(x => x.ReadyAtUtc <= now))
        {
            if (operation.Kind == "build")
            {
                var room = estate.Rooms.SingleOrDefault(x => x.Kind == operation.RoomKind);
                if (room is null)
                {
                    room = new Room { EstateId = estate.Id, SlotId = operation.RoomKind + "-1", Kind = operation.RoomKind,
                        Level = operation.TargetLevel, CreatedAtUtc = operation.ReadyAtUtc };
                    estate.Rooms.Add(room);
                    db.Add(room);
                    if (room.Kind is "platinum-workshop" or "spirit-workshop")
                    {
                        var resource = room.Kind == "platinum-workshop" ? "platinum" : "spirit";
                        var bonus = Deserialize<EstateOperationSnapshot>(operation.SnapshotJson).ProductionBonus;
                        db.Add(new RoomProduction { RoomId = room.Id, OwnerId = player.Id, Resource = resource,
                            PerHour = EstateContent.Level(room.Level).ProductionPerHour * (1 + bonus), BufferCapacity = await CapacityAsync(db, player, estate, resource, ct),
                            AccruedAtUtc = operation.ReadyAtUtc, ContentVersion = EstateContent.Data.Version });
                    }
                }
                else room.Level = operation.TargetLevel;
                if (room.Kind == "kapishche")
                {
                    var limit = EstateExtraContent.Level(room.Level).Squads;
                    var count = await db.Squads.CountAsync(x => x.PlayerId == player.Id, ct);
                    for (; count < limit; count++) db.Squads.Add(new Squad { PlayerId = player.Id });
                }
            }
            if (operation.Kind == "heal")
            {
                var hero = await db.PlayerHeroes.SingleAsync(x => x.Id == operation.TargetId && x.PlayerId == player.Id, ct);
                var template = HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
                var heroClass = template?.HeroClass switch { "Воитель" => HeroClass.Warrior, "Охотник" => HeroClass.Hunter,
                    "Чародей" => HeroClass.Sorcerer, "Целитель" => HeroClass.Healer, _ => (HeroClass)0 };
                Require(template is not null && Enum.IsDefined(heroClass), "CONTENT_UNAVAILABLE");
                var full = HeroStatsCalculator.Calculate(heroClass, (HeroRarity)template!.Rarity, hero.Level, hero.Stars);
                var home = await db.Cities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == player.CityId, ct);
                full = await HeroEquipmentBonuses.ApplyAsync(db, player.Id, hero.Id, full, ct);
                full = CityHeroBonuses.Apply(full, template!, home?.Buff);
                var hp = await db.Set<HeroCombatHealth>().SingleAsync(x => x.HeroId == hero.Id, ct);
                hp.Health = hp.MaxHealthAtSave = full.Health;
            }
            operation.Status = "ready";
        }
        var production = await db.Set<RoomProduction>().Where(x => x.OwnerId == player.Id).ToListAsync(ct);
        foreach (var item in production.Concat(db.Set<RoomProduction>().Local.Where(x => x.OwnerId == player.Id)).DistinctBy(x => x.RoomId))
            Accrue(item, now);
    }

    internal static void Accrue(RoomProduction production, DateTime now)
    {
        if (now <= production.AccruedAtUtc) return;
        var seconds = (now.Ticks - production.AccruedAtUtc.Ticks) / (decimal)TimeSpan.TicksPerSecond;
        production.Buffer = Math.Min(production.BufferCapacity, production.Buffer + production.PerHour * seconds / 3600m);
        production.AccruedAtUtc = now;
    }

    private static async Task<object> ClaimProductionAsync(AncientGameContext db, Player player, Estate estate, string roomId, DateTime now, CancellationToken ct)
    {
        var production = db.Set<RoomProduction>().Local.SingleOrDefault(x => x.RoomId == roomId && x.OwnerId == player.Id)
            ?? await db.Set<RoomProduction>().SingleOrDefaultAsync(x => x.RoomId == roomId && x.OwnerId == player.Id, ct);
        Require(production is not null, "NOT_FOUND");
        var capacity = await CapacityAsync(db, player, estate, production!.Resource, ct);
        var wallet = production!.Resource == "platinum" ? player.Platinum : player.SpiritEnergy;
        var amount = Math.Min(checked((int)decimal.Truncate(production.Buffer)), Math.Max(0, capacity - wallet));
        if (production.Resource == "platinum") player.Platinum = checked(player.Platinum + amount);
        else player.SpiritEnergy = checked(player.SpiritEnergy + amount);
        // Owner-approved: discard fractional part at claim, preserve ALL integer overflow in room.
        production.Buffer = decimal.Truncate(production.Buffer) - amount;
        if (production.Buffer == 0)
        {
            var level = estate.Rooms.Single(x => x.Id == roomId).Level;
            var bonus = await ResearchBonusAsync(db, player.Id, production.Resource + "-rate", ct);
            production.PerHour = EstateContent.Level(level).ProductionPerHour * (1 + bonus);
            production.BufferCapacity = capacity;
            production.ContentVersion = EstateContent.Data.Version;
        }
        return new { roomId, amount, remaining = production.Buffer, capacity, production.PerHour };
    }

    private static async Task<EstateInventory> InventoryAsync(AncientGameContext db, string owner, string item, CancellationToken ct)
    {
        var entry = db.Set<EstateInventory>().Local.SingleOrDefault(x => x.OwnerId == owner && x.Item == item)
            ?? await db.Set<EstateInventory>().SingleOrDefaultAsync(x => x.OwnerId == owner && x.Item == item, ct);
        if (entry is null) { entry = new() { OwnerId = owner, Item = item }; db.Add(entry); }
        return entry;
    }

    private static async Task<object> BuyBoosterAsync(AncientGameContext db, Player player, string duration, CancellationToken ct)
    {
        Require(Boosters.TryGetValue(duration, out var definition), "INVALID_BOOSTER");
        Require(player.DonationCoins >= definition.Coins, "INSUFFICIENT_RESOURCES");
        var inventory = await InventoryAsync(db, player.Id, "booster-" + duration, ct);
        player.DonationCoins -= definition.Coins;
        inventory.Amount = checked(inventory.Amount + 1);
        return new { inventory.Item, inventory.Amount, paidCoins = definition.Coins };
    }

    private static async Task<object> BoostAsync(AncientGameContext db, Player player, Estate estate, EstateCommand request, DateTime now, CancellationToken ct)
    {
        Require(Boosters.TryGetValue(request.Value, out var definition), "INVALID_BOOSTER");
        var operation = await db.Set<EstateOperation>().SingleOrDefaultAsync(x => x.Id == request.TargetId && x.OwnerId == player.Id, ct);
        Require(operation is not null, "NOT_FOUND");
        Require(operation!.Status == "running" && operation.ReadyAtUtc > now, "NOT_RUNNING");
        var inventory = await InventoryAsync(db, player.Id, "booster-" + request.Value, ct);
        Require(inventory.Amount > 0, "ITEM_REQUIRED");
        inventory.Amount--;
        var remaining = operation.ReadyAtUtc - now;
        operation.ReadyAtUtc = remaining.TotalSeconds <= definition.Seconds ? now : operation.ReadyAtUtc.AddSeconds(-definition.Seconds);
        await MaterializeAsync(db, player, estate, now, ct);
        return View(operation);
    }
}
