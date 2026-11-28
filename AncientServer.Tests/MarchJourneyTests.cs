using AncientServer.Models;
using AncientServer.Services;
using AncientServer.Services.Combat;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class MarchJourneyTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly Clock _clock = new();
    private string _squad = "";
    private string _hero = "";
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        var squad = new Squad { PlayerId = TestSeed.PlayerId };
        var hero = new PlayerHero { PlayerId = TestSeed.PlayerId, TemplateId = HeroContent.Templates.First(t => t.HeroClass == "Воитель").Id,
            TemplateVersion = 1, Level = 100, Stars = 1, CreatedAtUtc = _clock.Now };
        db.AddRange(squad, hero);
        db.SquadMembers.Add(new() { PlayerId = TestSeed.PlayerId, SquadId = squad.Id, PlayerHeroId = hero.Id, Position = 1 });
        await db.SaveChangesAsync(); _squad = squad.Id; _hero = hero.Id;
    }
    public Task DisposeAsync() => Task.CompletedTask;
    private async Task<MarchReply> Start(string command = "start", string kind = "camp", string? target = null, int city = 1)
    {
        await using var db = fixture.CreateContext();
        return await MarchJourney.StartAsync(db, TestSeed.PlayerId, _squad, city, kind, target ?? TestSeed.MobId, command, _clock);
    }
    private async Task<MarchReply> Advance(string id, bool recall = false, string owner = TestSeed.PlayerId)
    {
        await using var db = fixture.CreateContext();
        return await MarchJourney.AdvanceAsync(db, owner, id, recall, _clock);
    }
    [PostgresFact]
    public async Task ConcurrentStart_ReplaysOnce_AndFreezesRosterUntilReturn()
    {
        var replies = await Task.WhenAll(Start(), Start());
        Assert.All(replies, x => Assert.Equal("OK", x.Code));
        Assert.Equal(replies[0].March!.Id, replies[1].March!.Id);
        Assert.Equal("SQUAD_BUSY", (await Start("other")).Code);
        Assert.Equal("COMMAND_REUSED", (await Start(kind: "mine", target: TestSeed.MineId)).Code);
        var id = replies[0].March!.Id;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(RosterStatus.MarchActive, await SquadRoster.SetAsync(db, TestSeed.PlayerId, _squad, 1, null));
            Assert.Equal("PLAYER_BUSY", (await BattleSession.StartAsync(db, TestSeed.PlayerId, "camp", TestSeed.MobId, _squad, "battle", _clock)).Code);
        }
        Assert.Equal("NOT_FOUND", (await Advance(id, owner: "foreign")).Code);
        var recalled = (await Advance(id, true)).March!;
        _clock.Now = recalled.ArrivesAtUtc;
        var returned = (await Advance(id)).March!;
        Assert.False(returned.Active); Assert.Equal("returned", returned.Status);
        Assert.Equal(returned.ReturnedAtUtc, (await Advance(id, true)).March!.ReturnedAtUtc);
        await using var check = fixture.CreateContext();
        Assert.Equal(RosterStatus.Success, await SquadRoster.SetAsync(check, TestSeed.PlayerId, _squad, 1, null));
    }
    [PostgresFact]
    public async Task ArrivalEngagesBattle_AndCompletionStartsReturn()
    {
        var march = (await Start()).March!;
        await using (var db = fixture.CreateContext())
            Assert.Equal("NOT_ARRIVED", (await BattleSession.StartAsync(db, TestSeed.PlayerId, "camp", TestSeed.MobId, _squad, "march-" + march.Id, _clock, marchId: march.Id)).Code);
        _clock.Now = march.ArrivesAtUtc;
        Assert.Equal("arrived", (await Advance(march.Id)).March!.Status);
        string battle;
        await using (var db = fixture.CreateContext())
        {
            var reply = await BattleSession.StartAsync(db, TestSeed.PlayerId, "camp", TestSeed.MobId, _squad, "march-" + march.Id, _clock, marchId: march.Id);
            Assert.Equal("OK", reply.Code); battle = reply.Battle!.Id;
        }
        Assert.Equal("BATTLE_ACTIVE", (await Advance(march.Id, true)).Code);
        _clock.Now = _clock.Now.AddSeconds(121);
        await using (var db = fixture.CreateContext())
            Assert.Equal("OK", (await BattleSession.FinishAsync(db, TestSeed.PlayerId, battle, false, _clock)).Code);
        var back = (await Advance(march.Id)).March!;
        Assert.Equal("returning", back.Status);
        _clock.Now = back.ArrivesAtUtc;
        Assert.False((await Advance(march.Id)).March!.Active);
    }
    [PostgresFact]
    public async Task CrossCityTravel_UsesTargetContinentAccess_AndUnknownTargetsAreRejected()
    {
        await using (var db = fixture.CreateContext())
        {
            db.Continents.Add(new() { Id = 2, Name = "locked", IsAvailable = false });
            db.Cities.Add(new() { Id = 2, ContinentId = 2, Name = "remote", CenterX = 100, Level = 1 });
            await db.SaveChangesAsync();
        }
        Assert.Equal("CONTINENT_LOCKED", (await Start("locked", "city", "2", 2)).Code);
        Assert.Equal("NOT_FOUND", (await Start(target: "unknown")).Code);
        await using (var db = fixture.CreateContext())
        {
            (await db.Continents.SingleAsync(x => x.Id == 2)).IsAvailable = true;
            await db.SaveChangesAsync();
        }
        var started = await Start("remote", "city", "2", 2);
        Assert.Equal("OK", started.Code);
        Assert.True(started.March!.TravelTicks > 0);
        Assert.Equal(2, started.March.TargetCityId);
    }
    [PostgresFact]
    public async Task Mining_ReservesFiniteCargo_AndPaysOnceOnlyAfterReturn()
    {
        var march = (await Start("mine", "mine", TestSeed.MineId)).March!;
        _clock.Now = march.ArrivesAtUtc;
        var gathering = (await Advance(march.Id)).March!;
        Assert.Equal("gathering", gathering.Status);
        Assert.Equal(10, gathering.CargoAmount);
        Assert.Equal("GATHERING_ACTIVE", (await Advance(march.Id, true)).Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0, (await db.Cities.SingleAsync()).Mines.Single().Amount);
            Assert.Equal(TestSeed.PlayerPlatinum, (await db.Players.SingleAsync()).Platinum);
        }
        _clock.Now = gathering.ArrivesAtUtc;
        var back = (await Advance(march.Id)).March!;
        _clock.Now = back.ArrivesAtUtc;
        var replies = await Task.WhenAll(Advance(march.Id), Advance(march.Id));
        Assert.All(replies, x => Assert.False(x.March!.Active));
        await using var check = fixture.CreateContext();
        Assert.Equal(TestSeed.PlayerPlatinum + 10, (await check.Players.SingleAsync()).Platinum);
    }
    [PostgresFact]
    public async Task Capture_RequiresGuildRole_AndVictoryPersistsCityOwner()
    {
        await using (var db = fixture.CreateContext())
        {
            db.Add(new Guild { Id = "capture-guild", Name = "Capture", CreatedAtUtc = _clock.Now, ResearchJson = EstateCommands.Serialize(new GuildResearchState("capture-guild", null, Array.Empty<GuildResearchProgress>(), Array.Empty<GuildResearchReceipt>())) });
            db.Add(new GuildMembership { GuildId = "capture-guild", PlayerId = TestSeed.PlayerId, Role = "leader" });
            await db.SaveChangesAsync();
        }
        var march = (await Start("capture", "city", "1")).March!;
        _clock.Now = march.ArrivesAtUtc;
        await Advance(march.Id);
        string battle;
        await using (var db = fixture.CreateContext())
        {
            var reply = await BattleSession.StartAsync(db, TestSeed.PlayerId, "city", "1", _squad, "capture-battle", _clock, marchId: march.Id);
            Assert.Equal("OK", reply.Code); battle = reply.Battle!.Id;
        }
        _clock.Now = _clock.Now.AddSeconds(121);
        await using (var db = fixture.CreateContext())
        {
            var result = await BattleSession.FinishAsync(db, TestSeed.PlayerId, battle, false, _clock);
            Assert.Equal(CombatOutcome.AttackerWin, result.Battle!.Result!.Outcome);
        }
        await using var check = fixture.CreateContext();
        Assert.Equal("capture-guild", (await check.Cities.SingleAsync()).CastleOwnerGuildId);
    }

}
