using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class StoreAndGuideTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly TestClock _clock = new();

    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db, TestSeed.PlayerId, "provision", _clock)).Code);
    }
    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresFact]
    public async Task DailyGiftCannotBeClaimedTwiceByChangingCommandId()
    {
        var firstDay = await Task.WhenAll(
            Command("store-gift", "gift-a"), Command("store-gift", "gift-b"));
        Assert.Single(firstDay, result => result.Code == "OK");
        Assert.Single(firstDay, result => result.Code == "GIFT_CLAIMED");
        var winner = firstDay[0].Code == "OK" ? "gift-a" : "gift-b";
        Assert.True((await Command("store-gift", winner)).Replayed);
        _clock.Now = _clock.Now.AddDays(1);
        Assert.Equal("OK", (await Command("store-gift", "gift-next")).Code);
        await using var db = fixture.CreateContext();
        Assert.Equal(2, (await db.Set<EstateInventory>().SingleAsync(x => x.Item == Storefront.BoosterItem)).Amount);
        Assert.Equal(2, await db.CommandReceipts.CountAsync(r => r.Scope == Storefront.GiftScope));
    }

    [PostgresFact]
    public async Task GuideChecksActualRoomLevelAndReceipts()
    {
        Assert.Equal("TASK_INCOMPLETE", (await Command("guide-claim", "early", "platinum-workshop")).Code);
        Assert.Equal("OK", (await Command("build", "workshop", "platinum-workshop")).Code);
        _clock.Now = _clock.Now.AddMinutes(1);
        Assert.Equal("OK", (await Command("guide-claim", "ready", "platinum-workshop")).Code);
        Assert.True((await Command("guide-claim", "ready", "platinum-workshop")).Replayed);
        Assert.Equal("TASK_CLAIMED", (await Command("guide-claim", "different", "platinum-workshop")).Code);
        await using var db = fixture.CreateContext();
        Assert.Equal(150, (await db.Players.SingleAsync(p => p.Id == TestSeed.PlayerId)).DonationCoins);
    }

    [PostgresFact]
    public async Task CheckoutRequiresDemoFlagAndReturnsOneFixedReceipt()
    {
        Assert.Equal("PAYMENTS_UNAVAILABLE", (await Command("store-test-buy", "store", "hearth")).Code);
        Assert.Equal("OK", (await Command("store-test-buy", "store", "hearth", demo: true)).Code);
        Assert.True((await Command("store-test-buy", "store", "hearth", demo: true)).Replayed);
        Assert.Equal("COMMAND_REUSED", (await Command("store-test-buy", "store", "fortress", demo: true)).Code);
        await using var db = fixture.CreateContext();
        var start = EstateStartState.NewPlayer;
        Assert.Equal(TestSeed.PlayerPlatinum + start.Platinum + Storefront.Data.Packs[0].Reward.Platinum,
            (await db.Players.SingleAsync(p => p.Id == TestSeed.PlayerId)).Platinum);
    }

    private async Task<EstateReply> Command(string action, string id, string target = "", bool demo = false)
    {
        await using var db = fixture.CreateContext();
        return await EstateCommands.ExecuteAsync(db, TestSeed.PlayerId, action, new(id, target), _clock, demoCheckout: demo);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 15, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
