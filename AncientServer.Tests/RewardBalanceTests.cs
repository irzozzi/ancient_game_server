using AncientServer.Controllers;
using AncientServer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class RewardBalanceTests : IAsyncLifetime
{
    private readonly PostgresFixture _db;
    public RewardBalanceTests(PostgresFixture db) => _db = db;
    public Task InitializeAsync() => _db.ResetAsync();
    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public Task MobOverflow_DoesNotKillMobOrGrantExperience() => RejectOverflow("mob");

    [PostgresFact]
    public Task DungeonOverflow_DoesNotConsumeDailyEntry() => RejectOverflow("dungeon");

    [PostgresFact]
    public Task PromoOverflow_DoesNotConsumePromo() => RejectOverflow("promo");

    private async Task RejectOverflow(string source)
    {
        await using (var setup = _db.CreateContext())
        {
            (await setup.Players.SingleAsync()).Platinum = int.MaxValue;
            var city = await setup.Cities.SingleAsync();
            var mob = Assert.Single(city.MobCamps);
            mob.RewardMinPlatinum = mob.RewardMaxPlatinum = 1;
            var dungeon = Assert.Single(city.Dungeons);
            dungeon.RewardMinPlatinum = dungeon.RewardMaxPlatinum = 1;
            (await setup.PromoCodes.SingleAsync()).RewardPlatinum = 1;
            setup.Entry(city).Property(c => c.MobCamps).IsModified = true;
            setup.Entry(city).Property(c => c.Dungeons).IsModified = true;
            await setup.SaveChangesAsync();
        }

        await using var context = _db.CreateContext();
        IActionResult result = source switch
        {
            "mob" => await new GameController(context).AttackMobAtomicAsync(TestSeed.PlayerId, TestSeed.MobId),
            "dungeon" => await new DungeonController(context).EnterDungeonAtomicAsync(TestSeed.PlayerId, TestSeed.DungeonId),
            _ => await new PromoController(context).ActivateAtomicAsync(TestSeed.PromoCodeValue, TestSeed.PlayerId)
        };
        Assert.IsType<BadRequestObjectResult>(result);

        await using var verify = _db.CreateContext();
        var player = await verify.Players.SingleAsync();
        Assert.Equal(int.MaxValue, player.Platinum);
        Assert.Equal(0, player.Experience);
        Assert.Equal(0, player.SpiritEnergy);
        Assert.True(Assert.Single((await verify.Cities.SingleAsync()).MobCamps).IsAlive);
        Assert.Empty(await verify.DungeonCompletions.ToListAsync());
        var promo = await verify.PromoCodes.SingleAsync();
        Assert.Equal(0, promo.CurrentUses);
        Assert.Empty(promo.UsedByPlayerIds);
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    public void NegativeBalanceOrReward_IsRejected(int balance, int reward) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RewardBalance.Add(balance, reward));
}
