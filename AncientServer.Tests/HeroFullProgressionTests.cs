using System.Data;
using System.Text;
using AncientServer.Models;
using AncientServer.Services;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

public sealed class HeroFullCostTests
{
    [HeroXlsxFact]
    public void AllWorkbookPricesThrough220_MatchCellsForEveryRarity()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream = File.OpenRead(HeroMaterials.RequirePath());
        using var reader = ExcelReaderFactory.CreateReader(stream);
        var table = reader.AsDataSet().Tables["Рост персонажа и звезд"]!;
        Assert.Equal(249, HeroContent.Costs.Count);
        Assert.Equal(50, HeroContent.Templates.Select(t => t.Id).Distinct().Count());
        foreach (var row in HeroContent.Costs.Where(c => c.TargetLevel <= 220))
        {
            DataRow source = table.Rows[row.TargetLevel + 1];
            Assert.Equal(Convert.ToInt32(source[1]), row.Shards);
            Assert.Equal(Convert.ToInt32(source[2]), row.Badges);
            var text = Convert.ToString(source[3])!;
            var expected = text.Contains('/') ? text.Split('/').Select(int.Parse).ToArray() : new int[4];
            Assert.Equal(expected, row.FragmentsByRarity);
            Assert.False(row.IsProvisional);
        }
    }
    [Fact]
    public void DraftPrices221To250_AreMonotonic_AndPreserveRarityOrder()
    {
        var previous = HeroContent.Costs.Single(c => c.TargetLevel == 220);
        foreach (var row in HeroContent.Costs.Where(c => c.TargetLevel > 220))
        {
            Assert.True(row.IsProvisional);
            Assert.True(row.Shards > previous.Shards);
            Assert.True(row.Badges > previous.Badges);
            Assert.Equal(6, row.ShardTier);
            for (int i = 0; i < 4; i++)
            {
                Assert.True(row.FragmentsByRarity[i] > previous.FragmentsByRarity[i]);
                if (i > 0) Assert.True(row.FragmentsByRarity[i-1] >= row.FragmentsByRarity[i]);
            }
            previous = row;
        }
        Assert.False(HeroLevelUpCost.TryGetForHero(251, "heroes.hero.usynya", 1, out _));
        Assert.False(HeroLevelUpCost.TryGetForHero(101, "heroes.hero.missing", 1, out _));
    }
}

[Collection(PostgresFixture.CollectionName)]
public sealed class HeroFullProgressionTests : IAsyncLifetime
{
    private readonly PostgresFixture _db;
    public HeroFullProgressionTests(PostgresFixture db) => _db = db;
    public Task InitializeAsync() => _db.ResetAsync();
    public Task DisposeAsync() => _db.ResetAsync();

    private async Task Seed(int level, int fragments)
    {
        await using var db = _db.CreateContext();
        db.PlayerHeroes.Add(new PlayerHero { Id = "progress", PlayerId = TestSeed.PlayerId,
            TemplateId = "heroes.hero.usynya", TemplateVersion = 1, Stars = 1, Level = level, CreatedAtUtc = DateTime.UtcNow });
        db.PlayerHeroLevelResources.Add(new PlayerHeroLevelResources { PlayerId = TestSeed.PlayerId,
            ShardsTier5 = 10000, ShardsTier6 = 10000, Badges = 100000 });
        db.PlayerHeroFragments.Add(new PlayerHeroFragments { HeroId = "progress", Amount = fragments });
        await db.SaveChangesAsync();
    }
    [PostgresFact]
    public async Task Level100To101_UsesFragments_AndRetryCannotSpendAgain()
    {
        await Seed(100, 1000);
        await using (var db = _db.CreateContext())
        {
            var result = await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 100);
            Assert.Equal(HeroLevelUpStatus.Success, result.Status);
            Assert.Equal(8, result.Cost!.Value.Fragments);
        }
        await using (var db = _db.CreateContext())
            Assert.Equal(HeroLevelUpStatus.LevelMismatch,
                (await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 100)).Status);
        await using var verify = _db.CreateContext();
        Assert.Equal(992, (await verify.PlayerHeroFragments.SingleAsync()).Amount);
        Assert.Equal(101, (await verify.PlayerHeroes.SingleAsync()).Level);
    }
    [PostgresFact]
    public async Task MissingFragments_DoesNotSpendOtherResources()
    {
        await Seed(100, 0);
        await using (var db = _db.CreateContext())
            Assert.Equal(HeroLevelUpStatus.InsufficientResources,
                (await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 100)).Status);
        await using var verify = _db.CreateContext();
        Assert.Equal(100, (await verify.PlayerHeroes.SingleAsync()).Level);
        Assert.Equal(10000, (await verify.PlayerHeroLevelResources.SingleAsync()).ShardsTier5);
        Assert.Equal(100000, (await verify.PlayerHeroLevelResources.SingleAsync()).Badges);
    }
    [PostgresFact]
    public async Task ConcurrentLateLevelUp_SpendsFragmentsExactlyOnce()
    {
        await Seed(249, 10000);
        async Task<HeroLevelUpStatus> Advance()
        {
            await using var db = _db.CreateContext();
            return (await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 249)).Status;
        }
        var results = await Task.WhenAll(Advance(), Advance());
        Assert.Single(results, r => r == HeroLevelUpStatus.Success);
        Assert.Single(results, r => r == HeroLevelUpStatus.LevelMismatch);
        await using var verify = _db.CreateContext();
        Assert.Equal(9281, (await verify.PlayerHeroFragments.SingleAsync()).Amount);
    }
    [PostgresFact]
    public async Task LateLevelSaveFailure_RollsBackFragmentsWalletAndLevel()
    {
        await Seed(100, 1000);
        await using (var setup = _db.CreateContext())
            await setup.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION test_reject_hero_level() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'synthetic level failure'; END $$;
                CREATE TRIGGER test_reject_hero_level BEFORE UPDATE ON "PlayerHeroes"
                FOR EACH ROW EXECUTE FUNCTION test_reject_hero_level();
                """);
        try
        {
            await using var db = _db.CreateContext();
            await Assert.ThrowsAsync<DbUpdateException>(() => HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 100));
        }
        finally
        {
            await using var cleanup = _db.CreateContext();
            await cleanup.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER IF EXISTS test_reject_hero_level ON "PlayerHeroes";
                DROP FUNCTION IF EXISTS test_reject_hero_level();
                """);
        }
        await using var verify = _db.CreateContext();
        Assert.Equal(100, (await verify.PlayerHeroes.SingleAsync()).Level);
        Assert.Equal(1000, (await verify.PlayerHeroFragments.SingleAsync()).Amount);
        var wallet = await verify.PlayerHeroLevelResources.SingleAsync();
        Assert.Equal(10000, wallet.ShardsTier5);
        Assert.Equal(100000, wallet.Badges);
    }
    [PostgresFact]
    public async Task Draft249To250_IsPricedAndCapped()
    {
        await Seed(249, 10000);
        await using (var db = _db.CreateContext())
        {
            var result = await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 249);
            Assert.Equal(HeroLevelUpStatus.Success, result.Status);
            Assert.True(result.Cost!.Value.IsProvisional);
        }
        await using (var db = _db.CreateContext())
            Assert.Equal(HeroLevelUpStatus.MaxLevelReached,
                (await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, "progress", 250)).Status);
        await using var verify = _db.CreateContext();
        Assert.Equal(250, (await verify.PlayerHeroes.SingleAsync()).Level);
        Assert.Equal(9281, (await verify.PlayerHeroFragments.SingleAsync()).Amount);
    }
}
