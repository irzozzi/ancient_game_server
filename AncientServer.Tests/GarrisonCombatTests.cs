using AncientServer.Models;
using AncientServer.Services;
using AncientServer.Services.Combat;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class GarrisonCombatTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly Clock _clock = new();
    private string _squad = "", _defenderSquad = "", _defenderHero = "";
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        db.Add(new Player { Id = "defender", Username = "defender", CreatedAt = _clock.Now, LastLogin = _clock.Now, CityId = 1, ContinentId = 1, Level = 100 });
        foreach (var id in new[] { "attack-guild", "defend-guild" })
            db.Add(new Guild { Id = id, Name = id, CreatedAtUtc = _clock.Now,
                ResearchJson = EstateCommands.Serialize(new GuildResearchState(id, null, Array.Empty<GuildResearchProgress>(), Array.Empty<GuildResearchReceipt>())) });
        db.Add(new GuildMembership { GuildId = "attack-guild", PlayerId = TestSeed.PlayerId, Role = "leader" });
        db.Add(new GuildMembership { GuildId = "defend-guild", PlayerId = "defender", Role = "leader" });
        var template = HeroContent.Templates.First(x => x.HeroClass == "Воитель");
        foreach (var owner in new[] { TestSeed.PlayerId, "defender" })
        {
            var squad = new Squad { PlayerId = owner };
            var hero = new PlayerHero { PlayerId = owner, TemplateId = template.Id, TemplateVersion = template.Version,
                Level = owner == "defender" ? 30 : 100, Stars = 1, CreatedAtUtc = _clock.Now };
            db.AddRange(squad, hero);
            db.Add(new SquadMember { PlayerId = owner, SquadId = squad.Id, PlayerHeroId = hero.Id, Position = 1 });
            if (owner == "defender") { _defenderSquad = squad.Id; _defenderHero = hero.Id; }
            else _squad = squad.Id;
        }
        (await db.Cities.SingleAsync()).CastleOwnerGuildId = "defend-guild";
        db.Add(new CityGarrison { CityId = 1, OwnerId = "defender", SquadId = _defenderSquad });
        await db.SaveChangesAsync();
    }
    public Task DisposeAsync() => Task.CompletedTask;
    private async Task<BattleReply> Engage()
    {
        string id;
        await using (var db = fixture.CreateContext())
        {
            var march = await MarchJourney.StartAsync(db, TestSeed.PlayerId, _squad, 1, "city", "1", "capture", _clock);
            Assert.Equal("OK", march.Code); id = march.March!.Id; _clock.Now = march.March.ArrivesAtUtc;
        }
        await using var battleDb = fixture.CreateContext();
        return await BattleSession.StartAsync(battleDb, TestSeed.PlayerId, "city", "1", _squad, "battle", _clock, marchId: id);
    }
    [PostgresFact]
    public async Task DefendersAreReserved_HealthPersists_AndTheyCanReadBattleHistory()
    {
        var battle = await Engage(); Assert.Equal("OK", battle.Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(RosterStatus.BattleActive, await SquadRoster.SetAsync(db, "defender", _defenderSquad, 1, null));
            Assert.Equal(HeroLevelUpStatus.BattleActive, (await HeroLevelUp.ExecuteAsync(db, "defender", _defenderHero, 30)).Status);
            Assert.Equal("SQUAD_BUSY", (await MarchJourney.StartAsync(db, "defender", _defenderSquad, 1, "mine", TestSeed.MineId, "escape", _clock)).Code);
        }
        _clock.Now = _clock.Now.AddSeconds(121);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("OK", (await BattleSession.FinishAsync(db, TestSeed.PlayerId, battle.Battle!.Id, false, _clock)).Code);
        }
        await using var check = fixture.CreateContext();
        Assert.Equal(0, (await check.Set<HeroCombatHealth>().SingleAsync(x => x.HeroId == _defenderHero)).Health);
        Assert.Empty(await check.Set<BattleReservation>().ToListAsync());
        Assert.NotNull((await BattleSession.GetAsync(check, "defender", battle.Battle!.Id)).Battle!.Result);
        Assert.Equal("NOT_FOUND", (await BattleSession.GetAsync(check, "outsider", battle.Battle!.Id)).Code);
    }
    [PostgresFact]
    public async Task MarchingGarrisonIsAbsent_ButSelectionIsRetained()
    {
        await using (var db = fixture.CreateContext())
            Assert.Equal("OK", (await MarchJourney.StartAsync(db, "defender", _defenderSquad, 1, "mine", TestSeed.MineId, "away", _clock)).Code);
        var battle = await Engage(); Assert.Equal("OK", battle.Code);
        await using var check = fixture.CreateContext();
        Assert.False(await check.Set<BattleReservation>().AnyAsync(x => x.OwnerId == "defender"));
        Assert.Equal(_defenderSquad, (await check.Set<CityGarrison>().SingleAsync()).SquadId);
        Assert.Null((await check.Set<Battle>().SingleAsync()).DefendingPlayerId);
    }
}
