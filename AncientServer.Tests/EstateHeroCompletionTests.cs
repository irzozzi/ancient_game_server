using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class EstateHeroCompletionTests(PostgresFixture fixture) : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db, TestSeed.PlayerId, "init", TimeProvider.System)).Code);
    }
    public Task DisposeAsync() => fixture.ResetAsync();
    private async Task<EstateReply> Cmd(string action, string id, string target = "", string value = "")
    {
        await using var db = fixture.CreateContext();
        return await EstateCommands.ExecuteAsync(db, TestSeed.PlayerId, action, new(id, target, value), TimeProvider.System);
    }
    [PostgresFact]
    public async Task Starter_IsOnceAcrossConcurrentCommands_AndReplayIsSafe()
    {
        var replies = await Task.WhenAll(Cmd("hero-starter", "a"), Cmd("hero-starter", "b"));
        Assert.Single(replies, x => x.Code == "OK");
        Assert.Single(replies, x => x.Code == "ALREADY_CLAIMED");
        var id = replies[0].Code == "OK" ? "a" : "b";
        Assert.True((await Cmd("hero-starter", id)).Replayed);
        await using var db = fixture.CreateContext();
        var heroes = await db.PlayerHeroes.Where(x => x.PlayerId == TestSeed.PlayerId).ToListAsync();
        Assert.Equal(5, heroes.Count);
        Assert.Equal(5, heroes.Select(x => x.TemplateId).Distinct().Count());
    }
    [PostgresFact]
    public async Task Star_ChargesOnce_RejectsStaleStateAndForeignHero()
    {
        Assert.Equal("OK", (await Cmd("hero-starter", "start")).Code);
        string heroId;
        await using (var db = fixture.CreateContext())
        {
            var hero = await db.PlayerHeroes.FirstAsync(x => x.PlayerId == TestSeed.PlayerId);
            heroId = hero.Id;
            db.PlayerHeroFragments.Add(new() { HeroId = heroId, Amount = 100 });
            await db.SaveChangesAsync();
        }
        Assert.Equal("OK", (await Cmd("hero-star", "star", heroId, "1")).Code);
        Assert.True((await Cmd("hero-star", "star", heroId, "1")).Replayed);
        Assert.Equal("STAR_MISMATCH", (await Cmd("hero-star", "stale", heroId, "1")).Code);
        Assert.Equal("NOT_FOUND", (await Cmd("hero-star", "foreign", "missing", "1")).Code);
        await using var check = fixture.CreateContext();
        Assert.Equal(2, (await check.PlayerHeroes.SingleAsync(x => x.Id == heroId)).Stars);
        Assert.Equal(90, (await check.PlayerHeroFragments.SingleAsync(x => x.HeroId == heroId)).Amount);
    }
    [PostgresFact]
    public async Task Summon_ReplayChargesOnce_AndDuplicateBecomesFragments()
    {
        await Cmd("hero-starter", "start");
        int platinum;
        await using (var db = fixture.CreateContext())
        {
            var existing = await db.PlayerHeroes.Where(x => x.PlayerId == TestSeed.PlayerId).Select(x => x.TemplateId).ToListAsync();
            foreach (var template in HeroContent.Templates.Where(x => x.Season == 1 && !existing.Contains(x.Id)))
                PlayerHeroOwnership.Create(db, TestSeed.PlayerId, template.Id, template.Version, template.Rarity, DateTime.UtcNow);
            await db.SaveChangesAsync();
            platinum = (await db.Players.SingleAsync()).Platinum;
        }
        Assert.Equal("SUMMON_TYPE_REQUIRED", (await Cmd("hero-summon", "missing")).Code);
        Assert.Equal("BOOK_REQUIRED", (await Cmd("hero-summon", "myth", value: "myth")).Code);
        Assert.Equal("OK", (await Cmd("hero-summon", "summon", value: "ordinary")).Code);
        Assert.True((await Cmd("hero-summon", "summon", value: "ordinary")).Replayed);
        Assert.Equal("BOOK_REQUIRED", (await Cmd("hero-summon", "extra", value: "ordinary")).Code);
        await using var check = fixture.CreateContext();
        Assert.Equal(platinum, (await check.Players.SingleAsync()).Platinum);
        Assert.Equal(CompletionBalance.Data.DuplicateFragments, await check.PlayerHeroFragments.SumAsync(x => x.Amount));
    }

    [PostgresFact]
    public async Task MarketBuy_ValidatesOfferAndChargesExactlyOnce()
    {
        Assert.Equal("OFFER_UNAVAILABLE", (await Cmd("market-buy", "unknown", "missing", "1")).Code);
        Assert.Equal("INVALID_REQUEST", (await Cmd("market-buy", "negative", "book-ordinary", "-1")).Code);
        Assert.Equal("INSUFFICIENT_RESOURCES", (await Cmd("market-buy", "large", "book-divine", "1")).Code);
        Assert.Equal("OK", (await Cmd("market-buy", "market", "book-ordinary", "1")).Code);
        Assert.True((await Cmd("market-buy", "market", "book-ordinary", "1")).Replayed);
        Assert.Equal("COMMAND_REUSED", (await Cmd("market-buy", "market", "book-ordinary", "2")).Code);
        await using var db = fixture.CreateContext();
        Assert.Equal(0, (await db.Players.SingleAsync()).DonationCoins);
        Assert.Equal(1, (await db.Set<EstateInventory>().SingleAsync(e => e.Item == "summon-book:ordinary")).Amount);
    }

}
