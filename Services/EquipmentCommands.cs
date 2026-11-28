using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

internal static partial class EstateCommands
{
    internal static readonly string[] EquipmentSlots = { "head", "chest", "shoulders", "legs", "feet", "hands", "ring", "amulet", "weapon" };
    private static async Task<object> EquipmentCommandAsync(AncientGameContext db, Player player, Estate estate,
        string action, EstateCommand request, CancellationToken ct)
    {
        Require(!await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == player.Id, ct) &&
            !await db.Set<Battle>().AnyAsync(x => x.PlayerId == player.Id && x.Active, ct), "BATTLE_ACTIVE");
        Require(!await MarchJourney.BusyAsync(db, player.Id, ct), "MARCH_ACTIVE");
        EquipmentItem item;
        if (action == "forge-craft")
        {
            Require(RoomLevel(estate, "forge") > 0, "FORGE_REQUIRED");
            Require(EquipmentSlots.Contains(request.Value), "INVALID_REQUEST");
            await PayForgeAsync(db, player, 1, ct);
            item = new() { OwnerId = player.Id, Slot = request.Value };
            SetEquipmentStats(item); db.Add(item);
        }
        else
        {
            item = (await db.Set<EquipmentItem>().SingleOrDefaultAsync(x => x.Id == request.TargetId && x.OwnerId == player.Id, ct))!;
            Require(item is not null, "NOT_FOUND");
            if (action == "forge-upgrade")
            {
                Require(int.TryParse(request.Value, out var expected) && expected == item.Level, "LEVEL_MISMATCH");
                Require(item.Level < 35 && RoomLevel(estate, "forge") >= item.Level + 1, "LEVEL_REQUIRED");
                await PayForgeAsync(db, player, item.Level + 1, ct);
                item.Level++; SetEquipmentStats(item);
            }
            else
            {
                if (request.Value == "") item.HeroId = null;
                else
                {
                    Require(await db.PlayerHeroes.AnyAsync(x => x.Id == request.Value && x.PlayerId == player.Id, ct), "NOT_FOUND");
                    Require(!await db.Set<EstateOperation>().AnyAsync(x => x.Kind == "heal" && x.TargetId == request.Value && x.Status != "claimed", ct), "HERO_HEALING");
                    var previous = await db.Set<EquipmentItem>().SingleOrDefaultAsync(x => x.OwnerId == player.Id && x.HeroId == request.Value && x.Slot == item.Slot && x.Id != item.Id, ct);
                    if (previous is not null) { previous.HeroId = null; await db.SaveChangesAsync(ct); }
                    item.HeroId = request.Value;
                }
            }
        }
        return new { item.Id, item.Slot, item.Level, item.HeroId, item.Attack, item.Health, item.Armor, item.BalanceVersion };
    }
    private static async Task PayForgeAsync(AncientGameContext db, Player player, int level, CancellationToken ct)
    {
        var discount = Math.Min(.9m, await ResearchBonusAsync(db, player.Id, "forge-discount", ct));
        int platinum = checked((int)decimal.Ceiling(CompletionBalance.Data.ForgePlatinumPerLevel * (decimal)level * (1 - discount)));
        int spirit = checked((int)decimal.Ceiling(CompletionBalance.Data.ForgeSpiritPerLevel * (decimal)level * (1 - discount)));
        Require(player.Platinum >= platinum && player.SpiritEnergy >= spirit, "INSUFFICIENT_RESOURCES");
        player.Platinum -= platinum; player.SpiritEnergy -= spirit;
    }
    private static void SetEquipmentStats(EquipmentItem item)
    {
        item.Attack = item.Slot is "weapon" or "hands" or "ring" ? CompletionBalance.Data.EquipmentAttackPerLevel * item.Level : 0m;
        item.Health = item.Slot is "chest" or "amulet" or "legs" ? CompletionBalance.Data.EquipmentHealthPerLevel * item.Level : 0m;
        item.Armor = item.Slot is "head" or "shoulders" or "feet" ? CompletionBalance.Data.EquipmentArmorPerLevel * item.Level : 0;
    }
}

internal static class HeroEquipmentBonuses
{
    public static async Task<HeroStats> ApplyAsync(AncientGameContext db, string owner, string heroId, HeroStats full, CancellationToken ct)
    {
        var items = await db.Set<EquipmentItem>().AsNoTracking().Where(x => x.OwnerId == owner && x.HeroId == heroId).ToListAsync(ct);
        var faith = await db.Set<EstateInventory>().AsNoTracking().Where(x => x.OwnerId == owner && x.Item == "faith-blessing:" + heroId)
            .Select(x => x.Amount).FirstOrDefaultAsync(ct);
        return full with { Attack = full.Attack + items.Sum(x => x.Attack), Health = (full.Health + items.Sum(x => x.Health)) * (1 + faith * CompletionBalance.Data.FaithHealthPerLevel),
            Armor = checked(full.Armor + items.Sum(x => x.Armor)) };
    }
}
