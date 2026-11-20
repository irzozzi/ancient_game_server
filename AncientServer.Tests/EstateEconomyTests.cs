using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public sealed class EstateEconomyTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Owner = TestSeed.PlayerId;
    private readonly Clock _clock = new();
    private int _command;
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db, Owner, "test-init", _clock)).Code);
    }
    public Task DisposeAsync() => fixture.ResetAsync();
    private async Task<EstateReply> Cmd(string action, string target = "", string value = "", string? id = null, string owner = Owner)
    {
        await using var db = fixture.CreateContext();
        return await EstateCommands.ExecuteAsync(db, owner, action, new(id ?? "test-command-" + ++_command, target, value), _clock);
    }
    private static JsonElement Data(EstateReply reply) => JsonSerializer.SerializeToElement(reply.Data,
        new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static string Id(EstateReply reply) { Assert.Equal("OK", reply.Code); return Data(reply).GetProperty("id").GetString()!; }
    private async Task Read()
    {
        await using var db = fixture.CreateContext();
        Assert.Equal("OK", (await EstateCommands.ReadAsync(db, Owner, _clock)).Code);
    }
    private async Task Ready(string id)
    {
        await using var db = fixture.CreateContext();
        _clock.Now = (await db.Set<EstateOperation>().SingleAsync(x => x.Id == id)).ReadyAtUtc;
        await Read();
    }
    private async Task<string> Room(string kind, int level = 1, string owner = Owner)
    {
        await using var db = fixture.CreateContext();
        var estate = await db.Estates.SingleAsync(x => x.OwnerId == owner);
        var room = await db.Rooms.SingleOrDefaultAsync(x => x.EstateId == estate.Id && x.Kind == kind);
        if (room is null) { room = new() { EstateId = estate.Id, Kind = kind, SlotId = "test-" + kind, CreatedAtUtc = _clock.Now }; db.Add(room); }
        room.Level = level;
        await db.SaveChangesAsync();
        return room.Id;
    }

    [PostgresFact]
    public async Task Build_OfflineCompletionAppliesBeforeClaim_QueueAndReplayAreDurable()
    {
        var first = await Cmd("build", "platinum-workshop", id: "test-build");
        var id = Id(first);
        Assert.Equal("BUILDER_BUSY", (await Cmd("build", "spirit-workshop")).Code);
        Assert.Equal("NOT_READY", (await Cmd("claim", id)).Code);
        await Ready(id);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(1, await db.Rooms.Where(x => x.Kind == "platinum-workshop").Select(x => x.Level).SingleAsync());
            Assert.Equal(500m, (await db.Set<RoomProduction>().SingleAsync()).PerHour);
            Assert.Equal(1050, (await db.Players.SingleAsync(x => x.Id == Owner)).Platinum);
        }
        Assert.Equal("BUILDER_BUSY", (await Cmd("build", "spirit-workshop")).Code);
        Assert.True((await Cmd("build", "platinum-workshop", id: "test-build")).Replayed);
        Assert.Equal("COMMAND_REUSED", (await Cmd("build", "spirit-workshop", id: "test-build")).Code);
        Assert.Equal("OK", (await Cmd("claim", id, id: "test-claim")).Code);
        Assert.True((await Cmd("claim", id, id: "test-claim")).Replayed);
        Assert.Equal("ALREADY_CLAIMED", (await Cmd("claim", id)).Code);
        Assert.Equal("OK", (await Cmd("build", "spirit-workshop")).Code);
    }

    [PostgresFact]
    public async Task BuildRequirements_AndConcurrentStarts_DoNotLoseMoney()
    {
        Assert.Equal("ROOM_REQUIRED", (await Cmd("build", "kapishche")).Code);
        Assert.Equal("ROOM_REQUIRED", (await Cmd("build", "storage")).Code);
        Assert.Equal("LEVEL_REQUIRED", (await Cmd("build", "guild-hall")).Code);
        var replies = await Task.WhenAll(Cmd("build", "platinum-workshop", id: "test-race-a"), Cmd("build", "spirit-workshop", id: "test-race-b"));
        Assert.Single(replies, x => x.Code == "OK");
        Assert.Single(replies, x => x.Code == "BUILDER_BUSY");
        await using var db = fixture.CreateContext();
        Assert.Equal(1050, (await db.Players.SingleAsync(x => x.Id == Owner)).Platinum);
        Assert.Single(await db.Set<EstateOperation>().ToListAsync());
    }

    [PostgresFact]
    public async Task ContinuousProduction_FreezesAtBufferCap_PreservesOverflow_AndDiscardsFractionOnlyAtClaim()
    {
        var room = await Room("platinum-workshop");
        await using (var db = fixture.CreateContext())
        {
            db.Add(new RoomProduction { RoomId = room, OwnerId = Owner, Resource = "platinum", BufferCapacity = 2000,
                PerHour = 500, AccruedAtUtc = _clock.Now, ContentVersion = "test-snapshot" });
            await db.SaveChangesAsync();
        }
        _clock.Now = _clock.Now.AddHours(20);
        var first = await Cmd("production-claim", room, id: "test-production");
        Assert.Equal(900, Data(first).GetProperty("amount").GetInt32());
        Assert.Equal(1100m, Data(first).GetProperty("remaining").GetDecimal());
        Assert.True((await Cmd("production-claim", room, id: "test-production")).Replayed);
        _clock.Now = _clock.Now.AddHours(20);
        await Read();
        await using (var db = fixture.CreateContext())
        {
            var player = await db.Players.SingleAsync(x => x.Id == Owner); player.Platinum = 0;
            Assert.Equal(2000m, (await db.Set<RoomProduction>().SingleAsync()).Buffer);
            await db.SaveChangesAsync();
        }
        Assert.Equal(2000, Data(await Cmd("production-claim", room)).GetProperty("amount").GetInt32());
        _clock.Now = _clock.Now.AddSeconds(1);
        await Read();
        await Read();
        await using (var db = fixture.CreateContext()) Assert.InRange((await db.Set<RoomProduction>().SingleAsync()).Buffer, .1388m, .1390m);
        // A full wallet accepts no whole unit; claim drops just the fractional buffer.
        Assert.Equal(0m, Data(await Cmd("production-claim", room)).GetProperty("remaining").GetDecimal());
    }

    [PostgresFact]
    public async Task Shards_OnePaidBatch_ImmutableSnapshot_NoDoubleClaim()
    {
        var room = await Room("shard-workshop");
        var start = await Cmd("shards", room);
        var id = Id(start);
        Assert.Equal("ROOM_BUSY", (await Cmd("shards", room)).Code);
        await Room("shard-workshop", 2);
        await Ready(id);
        Assert.Equal("OK", (await Cmd("claim", id, id: "test-shard-claim")).Code);
        Assert.True((await Cmd("claim", id, id: "test-shard-claim")).Replayed);
        await using var db = fixture.CreateContext();
        Assert.Equal(2, (await db.PlayerHeroLevelResources.SingleAsync(x => x.PlayerId == Owner)).ShardsTier1);
        Assert.Equal(200, (await db.Players.SingleAsync(x => x.Id == Owner)).SpiritEnergy);
    }

    private async Task<string> WoundedHero(int number = 1)
    {
        await using var db = fixture.CreateContext();
        var template = HeroContent.Templates[number - 1];
        var hero = new PlayerHero { PlayerId = Owner, TemplateId = template.Id, TemplateVersion = template.Version,
            Stars = 1, Level = 1, CreatedAtUtc = _clock.Now };
        db.Add(hero);
        db.Add(new HeroCombatHealth { HeroId = hero.Id, Health = 50, MaxHealthAtSave = 100 });
        await db.SaveChangesAsync();
        return hero.Id;
    }

    [PostgresFact]
    public async Task Heal_RemovesRoster_BlocksReassignment_AndRestoresCurrentMaxOnlyAtReady()
    {
        await Room("hospital");
        var hero = await WoundedHero();
        await using (var db = fixture.CreateContext())
        {
            var squad = await db.Squads.SingleAsync(x => x.PlayerId == Owner);
            Assert.Equal(RosterStatus.Success, await SquadRoster.SetAsync(db, Owner, squad.Id, 1, hero));
        }
        var id = Id(await Cmd("heal", hero));
        Assert.Equal("HERO_HEALING", (await Cmd("heal", hero)).Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.SquadMembers.ToListAsync());
            var squad = await db.Squads.SingleAsync(x => x.PlayerId == Owner);
            Assert.Equal(RosterStatus.HeroHealing, await SquadRoster.SetAsync(db, Owner, squad.Id, 1, hero));
            var h = await db.PlayerHeroes.SingleAsync(x => x.Id == hero); h.Level = 2;
            await db.SaveChangesAsync();
        }
        await Ready(id);
        await using (var db = fixture.CreateContext())
        {
            var hp = await db.Set<HeroCombatHealth>().SingleAsync(x => x.HeroId == hero);
            Assert.Equal(hp.MaxHealthAtSave, hp.Health);
            Assert.NotEqual(100m, hp.Health);
        }
        Assert.Equal("OK", (await Cmd("claim", id)).Code);
        Assert.Equal("HERO_HEALTHY", (await Cmd("heal", hero)).Code);
        await using (var db = fixture.CreateContext())
        {
            var squad = await db.Squads.SingleAsync(x => x.PlayerId == Owner);
            Assert.Empty(await db.SquadMembers.ToListAsync());
            Assert.Equal(RosterStatus.Success, await SquadRoster.SetAsync(db, Owner, squad.Id, 1, hero));
        }
    }

    [PostgresFact]
    public async Task HospitalSlots_IncludeReadyUnclaimedHeroes()
    {
        await Room("hospital");
        var heroes = new List<string>();
        for (var n = 1; n <= 4; n++) heroes.Add(await WoundedHero(n));
        for (var n = 0; n < 3; n++) Assert.Equal("OK", (await Cmd("heal", heroes[n])).Code);
        Assert.Equal("HOSPITAL_FULL", (await Cmd("heal", heroes[3])).Code);
        _clock.Now = _clock.Now.AddHours(1); await Read();
        Assert.Equal("HOSPITAL_FULL", (await Cmd("heal", heroes[3])).Code);
    }

    [PostgresFact]
    public async Task Booster_SeparatePurchaseAndUse_ExcessBurns_ReplayConsumesOnce()
    {
        var id = Id(await Cmd("build", "platinum-workshop"));
        Assert.Equal("ITEM_REQUIRED", (await Cmd("boost", id, "5m")).Code);
        Assert.Equal("OK", (await Cmd("booster-buy", value: "5m", id: "test-buy")).Code);
        Assert.True((await Cmd("booster-buy", value: "5m", id: "test-buy")).Replayed);
        Assert.Equal("ready", Data(await Cmd("boost", id, "5m", "test-boost")).GetProperty("status").GetString());
        Assert.True((await Cmd("boost", id, "5m", "test-boost")).Replayed);
        Assert.Equal("NOT_RUNNING", (await Cmd("boost", id, "5m")).Code);
        await using var db = fixture.CreateContext();
        Assert.Equal(90, (await db.Players.SingleAsync(x => x.Id == Owner)).DonationCoins);
        Assert.Equal(0, (await db.Set<EstateInventory>().SingleAsync()).Amount);
    }

    [PostgresFact]
    public async Task OwnershipAndAuthentication_AreEnforced()
    {
        Assert.Equal("NOT_FOUND", (await Cmd("claim", "test-foreign-operation")).Code);
        await using var db = fixture.CreateContext();
        var controller = new EstateOperationsController(db, _clock) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await controller.Execute("build", new() { CommandId = "x", TargetId = "platinum-workshop" }));
        Assert.IsType<UnauthorizedResult>(await controller.My());
        controller.ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("playerId", Owner) })) } };
        Assert.IsType<BadRequestObjectResult>(await controller.Execute("cancel", new() { CommandId = "test-no-cancel" }));
    }

    [PostgresFact]
    public async Task ZeroHpCanHeal_AndUnsettledPlayersCannotProvision()
    {
        await Room("hospital");
        var hero = await WoundedHero();
        await using (var db = fixture.CreateContext())
        {
            (await db.Set<HeroCombatHealth>().SingleAsync()).Health = 0;
            db.Players.Add(new Player { Id = "test-unsettled-e", Username = "test_unsettled_e", PasswordHash = "TEST-ONLY",
                CreatedAt = _clock.Now, LastLogin = _clock.Now, Platinum = 123 });
            await db.SaveChangesAsync();
        }
        var start = await Cmd("heal", hero);
        Assert.Equal("OK", start.Code);
        Assert.Equal(100, Data(start).GetProperty("snapshot").GetProperty("spirit").GetInt32());
        await Ready(Id(start));
        Assert.Equal("OK", (await Cmd("claim", Id(start))).Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("SETTLEMENT_REQUIRED", (await EstateProvisioning.ProvisionAsync(db, "test-unsettled-e", "test-grant", _clock)).Code);
            Assert.Equal(123, (await db.Players.SingleAsync(x => x.Id == "test-unsettled-e")).Platinum);
            Assert.False(await db.Estates.AnyAsync(x => x.OwnerId == "test-unsettled-e"));
        }
    }

    [PostgresFact]
    public async Task SettlementHook_GrantsEstateOnce_AndUsesExistingSquadOnRecovery()
    {
        const string actor = "test-spawn-e";
        await using (var db = fixture.CreateContext())
        {
            db.Players.Add(new Player { Id = actor, Username = "test_spawn_e", PasswordHash = "TEST-ONLY", CreatedAt = _clock.Now, LastLogin = _clock.Now });
            db.Squads.Add(new Squad { PlayerId = actor });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var controller = new GameController(db) { ControllerContext = new() { HttpContext = new DefaultHttpContext
                { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("playerId", actor) })) } } };
            Assert.IsType<OkObjectResult>(await controller.SpawnOnContinent(new() { ContinentId = 1, CityId = 1, PlayerId = "test-spoofed" }));
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Single(await db.Estates.Where(x => x.OwnerId == actor).ToListAsync());
            Assert.Equal(1, await db.Squads.CountAsync(x => x.PlayerId == actor));
            var player = await db.Players.SingleAsync(x => x.Id == actor);
            Assert.Equal((1000, 1000, 100), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
            Assert.True((await EstateProvisioning.ProvisionAsync(db, actor, "settlement-start-v1", _clock)).Replayed);
        }
    }

    [PostgresFact]
    public async Task TransactionFailure_RollsBackWalletOperationAndReceipt()
    {
        await using (var db = fixture.CreateContext()) await db.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_reject_e_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN IF NEW."CommandId" = 'test-fail-e' THEN RAISE EXCEPTION 'test rollback'; END IF; RETURN NEW; END $$;
            CREATE TRIGGER test_reject_e_receipt BEFORE INSERT ON "CommandReceipts" FOR EACH ROW EXECUTE FUNCTION test_reject_e_receipt();
            """);
        try { await Assert.ThrowsAsync<DbUpdateException>(() => Cmd("build", "platinum-workshop", id: "test-fail-e")); }
        finally
        {
            await using var db = fixture.CreateContext();
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS test_reject_e_receipt ON \"CommandReceipts\"; DROP FUNCTION IF EXISTS test_reject_e_receipt();");
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(1100, (await db.Players.SingleAsync(x => x.Id == Owner)).Platinum);
            Assert.Empty(await db.Set<EstateOperation>().ToListAsync());
            Assert.False(await db.CommandReceipts.AnyAsync(x => x.CommandId == "test-fail-e"));
        }
    }
}
