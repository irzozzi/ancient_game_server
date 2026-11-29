using System.Globalization;
using System.Text.Json;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal sealed record Supplies(int Platinum, int Spirit, int Zlatniki, int Boosters);
internal sealed record StorePack(string Id, string Name, int Rubles, Supplies Reward);
internal sealed record StorefrontDocument(string Version, Supplies Gift, StorePack[] Packs);

internal static class Storefront
{
    internal const string GiftScope = "store.gift";
    internal const string BoosterItem = "booster-5m";
    internal static StorefrontDocument Data { get; } = Load();

    internal static string GiftId(DateTime now) => now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    internal static bool DemoCheckout(IHostEnvironment? environment, HttpContext http) =>
        environment?.IsEnvironment("Demo") == true && http.Connection.RemoteIpAddress is { } remote &&
        System.Net.IPAddress.IsLoopback(remote);

    private static StorefrontDocument Load()
    {
        using var json = typeof(Storefront).Assembly.GetManifestResourceStream("AncientServer.Content.storefront-demo.v1.json")!;
        var data = JsonSerializer.Deserialize<StorefrontDocument>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Invalid storefront");
        if (data.Packs.Length == 0 || data.Packs.Any(x => x.Rubles < 1 || x.Reward.Zlatniki != 0 || !Valid(x.Reward)) ||
            data.Packs.Select(x => x.Id).Distinct().Count() != data.Packs.Length || !Valid(data.Gift) ||
            !AdventureContent.Data.Boosters.Any(x => "booster-" + x.Id == BoosterItem))
            throw new InvalidOperationException("Invalid storefront values");
        return data;
    }

    private static bool Valid(Supplies reward) =>
        reward.Platinum >= 0 && reward.Spirit >= 0 && reward.Zlatniki >= 0 && reward.Boosters >= 0;
}

internal sealed record GuideStep(string Id, string Name, string Room, int Level, string Tip, Supplies Reward);

internal static class EstateGuide
{
    internal const string Scope = "estate.guide";
    internal static IReadOnlyList<GuideStep> Steps { get; } =
    [
        new("platinum-workshop", "Постройте платиновую мастерскую", "platinum-workshop", 1,
            "Платину из мастерской можно собирать для строительства и улучшений.", new(100, 0, 50, 0)),
        new("spirit-workshop", "Постройте мастерскую духа", "spirit-workshop", 1,
            "Энергия духа нужна для развития героев, производства осколков и лечения.", new(0, 100, 0, 0)),
        new("storage", "Постройте хранилище", "storage", 1,
            "Для хранилища нужны обе мастерские первого уровня. Хранилище увеличивает буферы мастерских.", new(250, 0, 0, 0)),
        new("kapishche-2", "Поднимите капище до 2 уровня", "kapishche", 2,
            "Капище повышает допустимые уровни комнат и героев. Сначала постройте хранилище.", new(250, 250, 0, 1)),
        new("kapishche-3", "Поднимите капище до 3 уровня", "kapishche", 3,
            "Улучшите обе мастерские и хранилище до 2 уровня. Третий уровень капища открывает дом гильдии.", new(0, 0, 200, 0))
    ];
}

internal static partial class EstateCommands
{
    private static async Task<object> StoreRewardAsync(AncientGameContext db, Player player, EstateCommand request,
        DateTime now, CancellationToken ct)
    {
        Require(request.Value == "", "INVALID_REQUEST");
        if (request.TargetId != "")
        {
            var pack = Storefront.Data.Packs.SingleOrDefault(p => p.Id == request.TargetId);
            Require(pack is not null, "OFFER_UNAVAILABLE");
            await GrantSuppliesAsync(db, player, pack!.Reward, ct);
            return new { pack.Id, pack.Reward, pack.Rubles, demo = true };
        }
        var id = Storefront.GiftId(now);
        Require(!await HasReceiptAsync(db, player.Id, Storefront.GiftScope, id, ct), "GIFT_CLAIMED");
        var gift = Storefront.Data.Gift;
        await GrantSuppliesAsync(db, player, gift, ct);
        RewardReceipt(db, player.Id, Storefront.GiftScope, id, gift, now);
        return new { reward = gift, resetsAtUtc = now.Date.AddDays(1) };
    }

    private static async Task<object> GuideRewardAsync(AncientGameContext db, Player player, Estate estate,
        EstateCommand request, DateTime now, CancellationToken ct)
    {
        Require(request.Value == "", "INVALID_REQUEST");
        var step = EstateGuide.Steps.SingleOrDefault(x => x.Id == request.TargetId);
        Require(step is not null, "NOT_FOUND");
        Require(!await HasReceiptAsync(db, player.Id, EstateGuide.Scope, step!.Id, ct), "TASK_CLAIMED");
        Require(RoomLevel(estate, step.Room) >= step.Level, "TASK_INCOMPLETE");
        await GrantSuppliesAsync(db, player, step.Reward, ct);
        RewardReceipt(db, player.Id, EstateGuide.Scope, step.Id, step.Reward, now);
        return new { step.Id, step.Reward };
    }

    private static async Task GrantSuppliesAsync(AncientGameContext db, Player player, Supplies supplies, CancellationToken ct)
    {
        player.Platinum = checked(player.Platinum + supplies.Platinum);
        player.SpiritEnergy = checked(player.SpiritEnergy + supplies.Spirit);
        player.DonationCoins = checked(player.DonationCoins + supplies.Zlatniki);
        if (supplies.Boosters > 0)
        {
            var booster = await InventoryAsync(db, player.Id, Storefront.BoosterItem, ct);
            booster.Amount = checked(booster.Amount + supplies.Boosters);
        }
    }

    private static Task<bool> HasReceiptAsync(AncientGameContext db, string player, string scope, string command, CancellationToken ct) =>
        db.CommandReceipts.AsNoTracking().AnyAsync(x => x.OwnerId == player && x.Scope == scope && x.CommandId == command, ct);

    private static void RewardReceipt(AncientGameContext db, string player, string scope, string command, Supplies reward, DateTime now) =>
        db.CommandReceipts.Add(new CommandReceipt { OwnerId = player, Scope = scope, CommandId = command,
            Fingerprint = new string('0', 64), CreatedAtUtc = now, ResponseStatus = 200, ResponseJson = Serialize(reward) });
}
