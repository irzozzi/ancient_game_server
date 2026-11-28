using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

internal static partial class EstateCommands
{
    private static async Task MaterializeFaithAsync(AncientGameContext db, Player player, Estate estate, DateTime now, CancellationToken ct)
    {
        var faith = await db.Set<FaithProgress>().SingleOrDefaultAsync(x => x.OwnerId == player.Id, ct);
        if (faith is null)
        {
            faith = new() { OwnerId = player.Id, AccruedAtUtc = estate.CreatedAtUtc, PerHour = CompletionBalance.Data.FaithBasePerHour, BufferCapacity = CompletionBalance.Data.FaithBufferPerCapital };
            db.Add(faith);
        }
        if (now <= faith.AccruedAtUtc) return;
        decimal hours = (now - faith.AccruedAtUtc).Ticks / (decimal)TimeSpan.TicksPerHour;
        faith.Buffer = Math.Min(faith.BufferCapacity, faith.Buffer + hours * faith.PerHour);
        faith.AccruedAtUtc = now;
    }
    private static async Task<object> ClaimFaithAsync(AncientGameContext db, Player player, Estate estate, CancellationToken ct)
    {
        var faith = db.Set<FaithProgress>().Local.SingleOrDefault(x => x.OwnerId == player.Id)
            ?? await db.Set<FaithProgress>().SingleAsync(x => x.OwnerId == player.Id, ct);
        int amount = Math.Min(int.MaxValue - faith.Followers, checked((int)decimal.Truncate(faith.Buffer)));
        faith.Followers += amount; faith.Buffer = decimal.Truncate(faith.Buffer) - amount;
        if (faith.Buffer == 0)
        {
            var level = RoomLevel(estate, "kapishche");
            faith.PerHour = level * CompletionBalance.Data.FaithBasePerHour * (1 + await ResearchBonusAsync(db, player.Id, "faith-growth", ct));
            faith.BufferCapacity = checked(level * CompletionBalance.Data.FaithBufferPerCapital);
        }
        return new { followers = amount, total = faith.Followers, faith.Buffer, faith.PerHour, faith.BalanceVersion };
    }
    private static async Task<object> FaithBlessAsync(AncientGameContext db, Player player, Estate estate, EstateCommand request, CancellationToken ct)
    {
        Require(!await MarchJourney.BusyAsync(db, player.Id, ct), "MARCH_ACTIVE");
        Require(!await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == player.Id, ct), "BATTLE_ACTIVE");
        Require(await db.PlayerHeroes.AnyAsync(x => x.Id == request.TargetId && x.PlayerId == player.Id, ct), "NOT_FOUND");
        Require(!await db.Set<EstateOperation>().AnyAsync(x => x.Kind == "heal" && x.TargetId == request.TargetId && x.Status != "claimed", ct), "HERO_HEALING");
        var blessing = await InventoryAsync(db, player.Id, "faith-blessing:" + request.TargetId, ct);
        Require(int.TryParse(request.Value, out var expected) && expected == blessing.Amount, "LEVEL_MISMATCH");
        Require(blessing.Amount < RoomLevel(estate, "kapishche"), "LEVEL_REQUIRED");
        int level = blessing.Amount + 1;
        var faith = db.Set<FaithProgress>().Local.SingleOrDefault(x => x.OwnerId == player.Id)
            ?? await db.Set<FaithProgress>().SingleAsync(x => x.OwnerId == player.Id, ct);
        Require(faith.Followers >= level * CompletionBalance.Data.FaithFollowersPerLevel && player.SpiritEnergy >= level * CompletionBalance.Data.FaithSpiritPerLevel, "INSUFFICIENT_RESOURCES");
        faith.Followers -= level * CompletionBalance.Data.FaithFollowersPerLevel; player.SpiritEnergy -= level * CompletionBalance.Data.FaithSpiritPerLevel; blessing.Amount++;
        return new { heroId = request.TargetId, level = blessing.Amount, bonusHealth = blessing.Amount * CompletionBalance.Data.FaithHealthPerLevel,
            balanceVersion = faith.BalanceVersion };
    }
}
