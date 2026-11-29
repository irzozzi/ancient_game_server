using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Models;
using AncientServer.Services;
using AncientServer.Services.Combat;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class BattleSessionTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly Clock _clock = new();
    private string _squad = string.Empty;
    private string _hero = string.Empty;
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        var squad = new Squad { PlayerId = TestSeed.PlayerId };
        var hero = new PlayerHero { PlayerId = TestSeed.PlayerId, TemplateId = HeroContent.Templates.First(t => t.HeroClass == "Воитель").Id,
            TemplateVersion = 1, Level = 100, Stars = 1, CreatedAtUtc = _clock.GetUtcNow().UtcDateTime };
        db.AddRange(squad, hero);
        db.SquadMembers.Add(new() { PlayerId = TestSeed.PlayerId, SquadId = squad.Id, PlayerHeroId = hero.Id, Position = 1 });
        await db.SaveChangesAsync();
        _squad = squad.Id; _hero = hero.Id;
    }
    public Task DisposeAsync() => Task.CompletedTask;
    private async Task<BattleReply> Start(string kind = "camp", string command = "test-command", string? squad = null, string? target = null)
    {
        await using var db = fixture.CreateContext();
        return await BattleSession.StartAsync(db, TestSeed.PlayerId, kind,
            target ?? (kind == "camp" ? TestSeed.MobId : TestSeed.DungeonId), squad ?? _squad, command, _clock);
    }
    private async Task<BattleReply> Finish(string id, bool cancel = false, string owner = TestSeed.PlayerId)
    {
        await using var db = fixture.CreateContext();
        return await BattleSession.FinishAsync(db, owner, id, cancel, _clock);
    }
    [Theory]
    [InlineData("camp")]
    [InlineData("dungeon")]
    public async Task RestartCompleteAndReplay_AwardOnlyOneTestReward_AndPersistHeroHealth(string kind)
    {
        var start = await Start(kind);
        Assert.Equal("OK", start.Code);
        var view = start.Battle!;
        Assert.True(view.Active); Assert.Null(view.Result); Assert.True(view.IsTest);
        Assert.Equal("dev.combat.v1", view.ProfileId);
        Assert.Equal("NOT_READY", (await Finish(view.Id)).Code);
        _clock.Advance(TimeSpan.FromSeconds(121));
        var complete = await Finish(view.Id);
        Assert.Equal(CombatOutcome.AttackerWin, complete.Battle!.Result!.Outcome);
        Assert.Equal(10, complete.Battle.AwardedTestTokens);
        Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(await Finish(view.Id)));
        Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(await Start(kind)));
        await using var db = fixture.CreateContext();
        Assert.Equal(10, (await db.Set<CombatTestWallet>().SingleAsync()).Tokens);
        var health = await db.Set<HeroCombatHealth>().SingleAsync();
        Assert.True(health.Health < health.MaxHealthAtSave);
        var player = await db.Players.SingleAsync(p => p.Id == TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum, player.Platinum); Assert.Equal(0, player.Experience);
        Assert.Equal(kind == "dungeon" ? 1 : 0, await db.DungeonCompletions.CountAsync());
        Assert.Equal(kind == "camp", !(await db.Cities.SingleAsync()).MobCamps.Single().IsAlive);
    }
    [PostgresFact]
    public async Task Campaign_RequiresPreviousClear_AndNeverPaysTwice()
    {
        var stage = AdventureContent.Data.Stages[0];
        var next = AdventureContent.Data.Stages[1];
        Assert.Equal("STAGE_LOCKED", (await Start("campaign", "early", target: next.Id)).Code);
        var battles = await Task.WhenAll(Start("campaign", "campaign-start", target: stage.Id), Start("campaign", "campaign-start", target: stage.Id));
        Assert.All(battles, b => Assert.Equal("OK", b.Code));
        var battle = battles[0].Battle!;
        Assert.Equal(battle.Id, battles[1].Battle!.Id);
        Assert.Equal(CampaignCombatProfile.Id, battle.ProfileId);
        Assert.Null(battle.Reward);
        Assert.Equal("NOT_READY", (await Finish(battle.Id)).Code);
        _clock.Advance(TimeSpan.FromSeconds(121));
        var win = await Finish(battle.Id);
        Assert.Equal(CombatOutcome.AttackerWin, win.Battle!.Result!.Outcome);
        Assert.Equal(stage.Badges, win.Battle.Reward!.Badges);
        Assert.Equal(stage.Platinum, win.Battle.Reward.Platinum);
        Assert.Equal(JsonSerializer.Serialize(win.Battle), JsonSerializer.Serialize((await Finish(battle.Id)).Battle));
        var replay = (await Start("campaign", "campaign-replay", target: stage.Id)).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        Assert.Equal(0, (await Finish(replay.Id)).Battle!.Reward!.Platinum);
        Assert.Equal("OK", (await Start("campaign", "next", target: next.Id)).Code);
        await using var db = fixture.CreateContext();
        Assert.Equal(battle.Id, (await db.Set<CampaignClear>().SingleAsync()).BattleId);
        Assert.Equal(TestSeed.PlayerPlatinum + stage.Platinum, (await db.Players.SingleAsync()).Platinum);
        Assert.Equal(stage.Badges, (await db.PlayerHeroLevelResources.SingleAsync()).Badges);
        Assert.Empty(await db.DungeonCompletions.ToListAsync());
        Assert.Empty(await db.Set<CombatTestWallet>().ToListAsync());
    }

    [Fact]
    public async Task SameCommandConcurrentStart_ProducesOneBattle_AndOtherCommandConflicts()
    {
        var replies = await Task.WhenAll(Start(), Start());
        Assert.All(replies, r => Assert.Equal("OK", r.Code));
        Assert.Equal(replies[0].Battle!.Id, replies[1].Battle!.Id);
        Assert.Equal("PLAYER_BUSY", (await Start(command: "different")).Code);
        Assert.Equal("COMMAND_REUSED", (await Start(kind: "dungeon")).Code);
        await using var db = fixture.CreateContext();
        Assert.Single(await db.Set<Battle>().ToListAsync());
        Assert.Equal(RosterStatus.BattleActive, await SquadRoster.SetAsync(db, TestSeed.PlayerId, _squad, 1, null));
    }
    [Fact]
    public async Task ConcurrentCompletion_AwardsOnce()
    {
        var started = (await Start()).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        var results = await Task.WhenAll(Finish(started.Id), Finish(started.Id));
        Assert.All(results, r => Assert.Equal("OK", r.Code));
        await using var db = fixture.CreateContext();
        Assert.Equal(10, (await db.Set<CombatTestWallet>().SingleAsync()).Tokens);
    }
    [Fact]
    public async Task CancelBeforeDeadline_IsLoss_PreservesOnlyElapsedDamage_AndNeverPays()
    {
        var started = (await Start()).Battle!;
        var cancelled = (await Finish(started.Id, cancel: true)).Battle!;
        Assert.True(cancelled.Cancelled);
        Assert.Equal(CombatOutcome.DefenderWin, cancelled.Result!.Outcome);
        Assert.Equal(0m, cancelled.Result.DurationSeconds);
        Assert.All(cancelled.Result.Events, e => Assert.Equal(0, e.TimeSeconds));
        Assert.Equal(0, cancelled.AwardedTestTokens);
        _clock.Advance(TimeSpan.FromSeconds(121));
        Assert.True((await Finish(started.Id)).Battle!.Cancelled);
        await using var db = fixture.CreateContext();
        Assert.Empty(await db.Set<CombatTestWallet>().ToListAsync());
        Assert.True((await db.Cities.SingleAsync()).MobCamps.Single().IsAlive);
    }
    [Fact]
    public async Task CancelAfterDeadline_FinalizesActualOutcome_AndForeignAccessIsHidden()
    {
        var started = (await Start()).Battle!;
        Assert.Equal("NOT_FOUND", (await Finish(started.Id, owner: "other")).Code);
        await using (var db = fixture.CreateContext()) Assert.Equal("NOT_FOUND", (await BattleSession.GetAsync(db, "other", started.Id)).Code);
        _clock.Advance(TimeSpan.FromSeconds(121));
        Assert.False((await Finish(started.Id, cancel: true)).Battle!.Cancelled);
    }
    [Fact]
    public async Task DungeonDayLimit_IsPersonalAndBasedOnEntryDay_AcrossMidnight()
    {
        _clock.Now = new DateTimeOffset(2026, 11, 1, 23, 59, 59, TimeSpan.Zero);
        var started = (await Start("dungeon")).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        Assert.Equal("OK", (await Finish(started.Id)).Code);
        await using (var db = fixture.CreateContext()) Assert.Equal(new DateOnly(2026, 11, 1), (await db.DungeonCompletions.SingleAsync()).CompletedOn);
        Assert.Equal("OK", (await Start("dungeon", "day-two")).Code);
    }
    [Fact]
    public async Task SameDayDungeonReplayWithNewCommand_IsRejected()
    {
        var started = (await Start("dungeon")).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121)); await Finish(started.Id);
        Assert.Equal("DAILY_LIMIT", (await Start("dungeon", "second")).Code);
    }
    [Fact]
    public async Task InvalidSquadEmptyRosterAndWoundedHero_AreRejectedWithoutBattle()
    {
        Assert.Equal("NOT_FOUND", (await Start(squad: "someone-elses-squad")).Code);
        await using (var db = fixture.CreateContext())
        {
            var hero = await db.PlayerHeroes.SingleAsync();
            var stats = HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Green, hero.Level, hero.Stars);
            db.Add(new HeroCombatHealth { HeroId = _hero, Health = stats.Health / 10, MaxHealthAtSave = stats.Health });
            await db.SaveChangesAsync();
        }
        Assert.Equal("HERO_WOUNDED", (await Start()).Code);
        await using (var db = fixture.CreateContext())
        {
            db.SquadMembers.RemoveRange(await db.SquadMembers.ToListAsync()); await db.SaveChangesAsync();
        }
        Assert.Equal("EMPTY_SQUAD", (await Start()).Code);
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.Set<Battle>().ToListAsync());
    }
    [Fact]
    public async Task DefeatRemovesIncapacitatedHeroFromSquad_AndNeverPays()
    {
        await using (var db = fixture.CreateContext()) { (await db.PlayerHeroes.SingleAsync()).Level = 1; await db.SaveChangesAsync(); }
        var started = (await Start()).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        var ended = (await Finish(started.Id)).Battle!;
        Assert.Equal(CombatOutcome.DefenderWin, ended.Result!.Outcome);
        Assert.Equal(0, ended.AwardedTestTokens);
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.SquadMembers.ToListAsync());
            Assert.Equal(0m, (await db.Set<HeroCombatHealth>().SingleAsync()).Health);
            Assert.Empty(await db.Set<CombatTestWallet>().ToListAsync());
        }
    }
    [Fact]
    public async Task ApiGateAndLegacyRoutes_CannotBypassCombat()
    {
        await using var db = fixture.CreateContext();
        var controller = new CombatController(db, new Environment("Production"), _clock);
        controller.ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } };
        Assert.Equal(409, Assert.IsType<ConflictObjectResult>(await controller.StartCamp(TestSeed.MobId, new() { SquadId = _squad, CommandId = "test" })).StatusCode);
        controller.ControllerContext.HttpContext.User = new();
        Assert.IsType<UnauthorizedResult>(await controller.Get("id"));
        var dungeon = new DungeonController(db) { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } } };
        Assert.Equal(410, Assert.IsType<ObjectResult>(await dungeon.EnterDungeon(TestSeed.DungeonId)).StatusCode);
        var game = new GameController(db) { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } } };
        Assert.Equal(410, Assert.IsType<ObjectResult>(await game.AttackMob(TestSeed.MobId, new())).StatusCode);
        Assert.Empty(await db.Set<Battle>().ToListAsync());
    }
    [Fact]
    public async Task CompetingPlayerCannotReserveSameCamp_ButDungeonIsPersonal()
    {
        await using (var db = fixture.CreateContext())
        {
            db.Players.Add(new Player { Id = "other", Username = "other", CityId = 1, ContinentId = 1,
                CreatedAt = _clock.Now.UtcDateTime, LastLogin = _clock.Now.UtcDateTime, Level = 100 });
            db.Squads.Add(new Squad { Id = "other-squad", PlayerId = "other" });
            await db.SaveChangesAsync();
        }
        var battle = (await Start()).Battle!;
        await using (var db = fixture.CreateContext())
        {
            var reply = await BattleSession.StartAsync(db, "other", "camp", TestSeed.MobId, "other-squad", "other-command", _clock);
            Assert.Equal("TARGET_BUSY", reply.Code);
        }
        await Finish(battle.Id, cancel: true);
        await using (var db = fixture.CreateContext())
        {
            var reply = await BattleSession.StartAsync(db, "other", "camp", TestSeed.MobId, "other-squad", "other-command", _clock);
            Assert.Equal("EMPTY_SQUAD", reply.Code); // Reservation was released.
        }
    }
    [Fact]
    public async Task ProgressionIsBlockedDuringBattle_AndUnknownTargetCannotStart()
    {
        Assert.Equal("NOT_FOUND", (await Start(target: "missing")).Code);
        await Start();
        await using var db = fixture.CreateContext();
        Assert.Equal(HeroLevelUpStatus.BattleActive,
            (await HeroLevelUp.ExecuteAsync(db, TestSeed.PlayerId, _hero, 100)).Status);
    }
    [Fact]
    public async Task RewardWriteFailure_RollsBackBattleHealthAndCamp_ThenRetryWorks()
    {
        var battle = (await Start()).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        await using (var db = fixture.CreateContext())
            await db.Database.ExecuteSqlRawAsync("""
                CREATE OR REPLACE FUNCTION combat_test_fail() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'combat test injected failure'; END $$;
                CREATE TRIGGER combat_test_fail BEFORE INSERT OR UPDATE ON "CombatTestWallets"
                FOR EACH ROW EXECUTE FUNCTION combat_test_fail();
                """);
        try { Assert.NotNull(await Record.ExceptionAsync(() => Finish(battle.Id))); }
        finally
        {
            await using var db = fixture.CreateContext();
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER combat_test_fail ON \"CombatTestWallets\"; DROP FUNCTION combat_test_fail();");
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.True((await db.Set<Battle>().SingleAsync()).Active);
            Assert.Empty(await db.Set<HeroCombatHealth>().ToListAsync());
            Assert.Empty(await db.Set<CombatTestWallet>().ToListAsync());
            Assert.True((await db.Cities.SingleAsync()).MobCamps.Single().IsAlive);
        }
        Assert.Equal(10, (await Finish(battle.Id)).Battle!.AwardedTestTokens);
    }
    [Fact]
    public async Task CancelAndCompleteRace_HasOneTerminalResult()
    {
        var battle = (await Start("dungeon")).Battle!;
        _clock.Advance(TimeSpan.FromSeconds(121));
        var results = await Task.WhenAll(Finish(battle.Id, true), Finish(battle.Id));
        Assert.Equal(JsonSerializer.Serialize(results[0]), JsonSerializer.Serialize(results[1]));
        await using var db = fixture.CreateContext();
        Assert.Single(await db.DungeonCompletions.ToListAsync());
        Assert.Equal(10, (await db.Set<CombatTestWallet>().SingleAsync()).Tokens);
    }
    [Fact]
    public async Task DevelopmentApi_ResumesOwnBattleAndExposesOnlyOwnSavedState()
    {
        string id;
        await using (var db = fixture.CreateContext())
        {
            var api = new CombatController(db, new Environment("Development"), _clock)
            { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } } };
            var started = Assert.IsType<OkObjectResult>(await api.StartCamp(TestSeed.MobId,
                new() { SquadId = _squad, CommandId = "api-command" }));
            id = Assert.IsType<BattleView>(started.Value).Id;
        }
        await using (var db = fixture.CreateContext())
        {
            var api = new CombatController(db, new Environment("Development"), _clock)
            { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } } };
            var state = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.MyState()).Value);
            Assert.Equal(id, state.GetProperty("activeBattleId").GetString());
            Assert.Equal(0, state.GetProperty("testTokens").GetInt64());
            Assert.Empty(state.GetProperty("savedHealth").EnumerateArray());
            Assert.Null(Assert.IsType<BattleView>(Assert.IsType<OkObjectResult>(await api.Get(id)).Value).Result);
        }
        _clock.Advance(TimeSpan.FromSeconds(121)); await Finish(id);
        await using (var db = fixture.CreateContext())
        {
            var api = new CombatController(db, new Environment("Development"), _clock)
            { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Owner() } } };
            var state = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.MyState()).Value);
            Assert.Equal(JsonValueKind.Null, state.GetProperty("activeBattleId").ValueKind);
            Assert.Equal(10, state.GetProperty("testTokens").GetInt64());
            Assert.Single(state.GetProperty("savedHealth").EnumerateArray());
        }
    }
    [PostgresFact]
    public async Task IndependentSquadsCanFightConcurrently_AndRewardsRemainAtomic()
    {
        string secondSquad;
        await using (var db = fixture.CreateContext())
        {
            var firstTemplate = (await db.PlayerHeroes.SingleAsync()).TemplateId;
            var template = HeroContent.Templates.First(x => x.Id != firstTemplate);
            var squad = new Squad { PlayerId = TestSeed.PlayerId };
            var hero = new PlayerHero { PlayerId = TestSeed.PlayerId, TemplateId = template.Id, TemplateVersion = template.Version,
                Level = 100, Stars = 1, CreatedAtUtc = _clock.Now.UtcDateTime };
            db.AddRange(squad, hero);
            db.Add(new SquadMember { PlayerId = TestSeed.PlayerId, SquadId = squad.Id, PlayerHeroId = hero.Id, Position = 1 });
            var city = await db.Cities.SingleAsync();
            city.MobCamps.Add(new MobCamp { Id = "second-camp", Level = 1 });
            db.Entry(city).Property(x => x.MobCamps).IsModified = true;
            await db.SaveChangesAsync(); secondSquad = squad.Id;
        }
        var one = await Start(command: "first-squad");
        var two = await Start(command: "second-squad", squad: secondSquad, target: "second-camp");
        Assert.Equal("OK", one.Code); Assert.Equal("OK", two.Code);
        _clock.Advance(TimeSpan.FromSeconds(121));
        var completed = await Task.WhenAll(Finish(one.Battle!.Id), Finish(two.Battle!.Id));
        Assert.All(completed, x => Assert.Equal(CombatOutcome.AttackerWin, x.Battle!.Result!.Outcome));
        await using var check = fixture.CreateContext();
        Assert.Equal(20, (await check.Set<CombatTestWallet>().SingleAsync()).Tokens);
        Assert.False(await check.Set<Battle>().AnyAsync(x => x.Active));
    }

    [PostgresFact]
    public async Task LiveTimelineCannotLeakFutureEventsSeedOrForeignBattles()
    {
        var started = (await Start()).Battle!;
        await using var db = fixture.CreateContext();
        var initial = await BattleTimelineReader.ReadAsync(db, TestSeed.PlayerId, started.Id, 0, _clock);
        Assert.Equal("OK", initial.Code);
        Assert.All(initial.Data!.Events, x => Assert.Equal(0, x.TimeSeconds));
        _clock.Advance(TimeSpan.FromSeconds(1));
        var next = await BattleTimelineReader.ReadAsync(db, TestSeed.PlayerId, started.Id, initial.Data.Cursor, _clock);
        Assert.All(next.Data!.Events, x => Assert.InRange(x.TimeSeconds, 0m, 1m));
        var serialized = JsonSerializer.Serialize(next);
        Assert.DoesNotContain("seed", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("outcome", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("NOT_FOUND", (await BattleTimelineReader.ReadAsync(db, "foreign", started.Id, 0, _clock)).Code);
        Assert.Equal("INVALID_REQUEST", (await BattleTimelineReader.ReadAsync(db, TestSeed.PlayerId, started.Id, -1, _clock)).Code);
    }

    private static ClaimsPrincipal Owner() => new(new ClaimsIdentity(new[] { new Claim("playerId", TestSeed.PlayerId) }, "test"));
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan time) => Now += time;
    }
    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "AncientServer.Tests";
        public string ContentRootPath { get; set; } = "/tmp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
