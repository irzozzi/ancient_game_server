using System.Text.Json;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public sealed class EstateGuildTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Owner = TestSeed.PlayerId;
    private const string Other = "test-e-guild-other";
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
        db.Players.Add(new Player { Id = Other, Username = "test_guild_other", PasswordHash = "TEST-ONLY", CityId = 1,
            CreatedAt = _clock.Now, LastLogin = _clock.Now, IsActive = true });
        await db.SaveChangesAsync();
        foreach (var owner in new[] { Owner, Other })
        {
            Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db, owner, "test-provision", _clock)).Code);
            var estate = await db.Estates.SingleAsync(x => x.OwnerId == owner);
            var capital = await db.Rooms.SingleAsync(x => x.EstateId == estate.Id);
            capital.Level = 3;
            db.Rooms.Add(new() { EstateId = estate.Id, SlotId = "test-guild-hall", Kind = "guild-hall", Level = 1, CreatedAtUtc = _clock.Now });
            await db.SaveChangesAsync();
        }
    }
    public Task DisposeAsync() => fixture.ResetAsync();
    private async Task<EstateReply> Cmd(string action, string target = "", string value = "", string owner = Owner, string? id = null)
    {
        await using var db = fixture.CreateContext();
        return await EstateCommands.ExecuteAsync(db, owner, action, new(id ?? "test-guild-" + Interlocked.Increment(ref _command), target, value), _clock);
    }
    private static JsonElement Data(EstateReply reply) => JsonSerializer.SerializeToElement(reply.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private async Task<string> Create()
    {
        var result = await Cmd("guild-create", value: "Test Guild");
        Assert.Equal("OK", result.Code);
        return Data(result).GetProperty("id").GetString()!;
    }
    private async Task SeedResearch(string guild, string active, params GuildResearchProgress[] progress)
    {
        await using var db = fixture.CreateContext();
        (await db.Set<Guild>().SingleAsync(x => x.Id == guild)).ResearchJson = EstateCommands.Serialize(new GuildResearchState(guild, active, progress, Array.Empty<GuildResearchReceipt>()));
        await db.SaveChangesAsync();
    }

    [PostgresFact]
    public async Task MembershipRolesAndLeadership_AreRealAndDurable()
    {
        var guild = await Create();
        Assert.Equal("MEMBERSHIP_REQUIRED", (await Cmd("research-contribute", "gathering-1", "platinum", Other)).Code);
        Assert.Equal("OK", (await Cmd("guild-join", guild, owner: Other)).Code);
        Assert.Equal("ALREADY_MEMBER", (await Cmd("guild-create", value: "Another", owner: Other)).Code);
        Assert.Equal("FORBIDDEN", (await Cmd("research-select", "gathering-1", owner: Other)).Code);
        Assert.Equal("OK", (await Cmd("guild-role", Other, "officer")).Code);
        Assert.Equal("OK", (await Cmd("research-select", "gathering-1", owner: Other)).Code);
        Assert.Equal("TRANSFER_LEADERSHIP_FIRST", (await Cmd("guild-leave")).Code);
        Assert.Equal("OK", (await Cmd("guild-transfer", Other)).Code);
        Assert.Equal("FORBIDDEN", (await Cmd("guild-role", Other, "member")).Code);
        Assert.Equal("OK", (await Cmd("guild-leave")).Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(Other, (await db.Set<GuildMembership>().SingleAsync()).PlayerId);
            Assert.Equal("leader", (await db.Set<GuildMembership>().SingleAsync()).Role);
            Assert.Equal("", (await db.Players.SingleAsync(x => x.Id == Owner)).GuildId);
        }
        Assert.Equal("OK", (await Cmd("guild-leave", owner: Other)).Code);
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.Set<Guild>().ToListAsync());
    }

    [PostgresFact]
    public async Task Contributions_AlternativeCurrencies_ReplayAndChangedPayment_AreAtomic()
    {
        var guild = await Create();
        Assert.Equal("OK", (await Cmd("research-select", "gathering-1")).Code);
        Assert.Equal("OK", (await Cmd("research-contribute", "gathering-1", "platinum", id: "test-point")).Code);
        Assert.True((await Cmd("research-contribute", "gathering-1", "platinum", id: "test-point")).Replayed);
        Assert.Equal("COMMAND_REUSED", (await Cmd("research-contribute", "gathering-1", "donation", id: "test-point")).Code);
        Assert.Equal("OK", (await Cmd("research-contribute", "gathering-1", "donation")).Code);
        await using var db = fixture.CreateContext();
        var player = await db.Players.SingleAsync(x => x.Id == Owner);
        Assert.Equal((850, 90), (player.Platinum, player.DonationCoins));
        var state = EstateCommands.Deserialize<GuildResearchState>((await db.Set<Guild>().SingleAsync(x => x.Id == guild)).ResearchJson);
        Assert.Equal(2, Assert.Single(state.Progress).Points);
    }

    [PostgresFact]
    public async Task DailyGuildTask_CountsWinsAndPaysOnlyOnce()
    {
        var guild = await Create();
        Assert.Equal("TASK_INCOMPLETE", (await Cmd("guild-task-claim", "camp")).Code);
        await using (var db = fixture.CreateContext())
        {
            var now = _clock.Now;
            db.AddRange(
                new Battle { PlayerId = Owner, CityId = 1, SquadId = "fixture", CommandId = "won1", Kind = "camp",
                    Active = false, ProfileId = "world.combat.provisional.v1", StartedAtUtc = now, ReadyAtUtc = now, FinishedAtUtc = now, SnapshotJson = "{}", PlannedResultJson = "{}", FinalResultJson = "{\"Outcome\":1}" },
                new Battle { PlayerId = Owner, CityId = 1, SquadId = "fixture", CommandId = "lost", Kind = "camp",
                    Active = false, ProfileId = "world.combat.provisional.v1", StartedAtUtc = now, ReadyAtUtc = now, FinishedAtUtc = now, SnapshotJson = "{}", PlannedResultJson = "{}", FinalResultJson = "{\"Outcome\":2}" });
            await db.SaveChangesAsync();
        }
        Assert.Equal("TASK_INCOMPLETE", (await Cmd("guild-task-claim", "camp")).Code);
        await using (var db = fixture.CreateContext())
        {
            var now = _clock.Now;
            db.Add(new Battle { PlayerId = Owner, CityId = 1, SquadId = "fixture", CommandId = "won2", Kind = "camp",
                Active = false, ProfileId = "world.combat.provisional.v1", StartedAtUtc = now, ReadyAtUtc = now, FinishedAtUtc = now, SnapshotJson = "{}", PlannedResultJson = "{}", FinalResultJson = "{\"Outcome\":1}" });
            await db.SaveChangesAsync();
        }
        var replies = await Task.WhenAll(Cmd("guild-task-claim", "camp"), Cmd("guild-task-claim", "camp"));
        Assert.Single(replies, r => r.Code == "OK");
        Assert.Single(replies, r => r.Code == "TASK_CLAIMED");
        await using var check = fixture.CreateContext();
        Assert.Equal(200, (await check.Players.SingleAsync(x => x.Id == Owner)).DonationCoins);
        Assert.Single(await check.Set<GuildEvent>().Where(x => x.GuildId == guild).ToListAsync());
    }

    [PostgresFact]
    public async Task TwoMembersAtLastPoint_AdvanceOnce_ThenStartNextLevelFromZero()
    {
        var guild = await Create();
        Assert.Equal("OK", (await Cmd("guild-join", guild, owner: Other)).Code);
        await SeedResearch(guild, "gathering-1", new GuildResearchProgress("gathering-1", 0, 199));
        var replies = await Task.WhenAll(Cmd("research-contribute", "gathering-1", "platinum", id: "test-race-a"),
            Cmd("research-contribute", "gathering-1", "platinum", Other, "test-race-b"));
        Assert.All(replies, x => Assert.Equal("OK", x.Code));
        await using var db = fixture.CreateContext();
        var state = EstateCommands.Deserialize<GuildResearchState>((await db.Set<Guild>().SingleAsync()).ResearchJson);
        Assert.Equal(new GuildResearchProgress("gathering-1", 1, 1), Assert.Single(state.Progress));
    }

    [PostgresFact]
    public async Task LastPointOfLevelFive_RejectsSecondContributorWithoutCharging()
    {
        var guild = await Create();
        Assert.Equal("OK", (await Cmd("guild-join", guild, owner: Other)).Code);
        await SeedResearch(guild, "gathering-1", new GuildResearchProgress("gathering-1", 4, 999));
        var results = await Task.WhenAll(Cmd("research-contribute", "gathering-1", "donation", id: "test-final-a"),
            Cmd("research-contribute", "gathering-1", "donation", Other, "test-final-b"));
        Assert.Single(results, x => x.Code == "OK");
        Assert.Single(results, x => x.Code == "MAX_LEVEL");
        await using var db = fixture.CreateContext();
        Assert.Equal(190, await db.Players.SumAsync(x => x.DonationCoins));
        var state = EstateCommands.Deserialize<GuildResearchState>((await db.Set<Guild>().SingleAsync()).ResearchJson);
        Assert.Null(state.ActiveNodeId);
        Assert.Equal(new GuildResearchProgress("gathering-1", 5, 0), Assert.Single(state.Progress));
    }

    [PostgresFact]
    public async Task RealResearchBonus_AffectsBuildDuration_AndLeavePreservesRunningSnapshot()
    {
        var guild = await Create();
        Assert.Equal("OK", (await Cmd("guild-join", guild, owner: Other)).Code);
        Assert.Equal("PREDECESSOR_REQUIRED", (await Cmd("research-select", "construction-1")).Code);
        await SeedResearch(guild, "construction-1", new GuildResearchProgress("gathering-1", 3, 0), new GuildResearchProgress("construction-1", 0, 199));
        Assert.Equal("OK", (await Cmd("research-contribute", "construction-1", "platinum")).Code);
        var start = await Cmd("build", "platinum-workshop");
        Assert.Equal("OK", start.Code);
        var operationId = Data(start).GetProperty("id").GetString()!;
        DateTime deadline;
        await using (var db = fixture.CreateContext())
        {
            var operation = await db.Set<EstateOperation>().SingleAsync();
            deadline = operation.ReadyAtUtc;
            Assert.InRange((deadline - operation.StartedAtUtc).TotalSeconds, 2.97029, 2.97031);
        }
        Assert.Equal("OK", (await Cmd("guild-transfer", Other)).Code);
        Assert.Equal("OK", (await Cmd("guild-leave")).Code);
        _clock.Now = deadline.AddSeconds(1);
        Assert.Equal("OK", (await Cmd("claim", operationId)).Code);
        Assert.Equal("OK", (await Cmd("build", "spirit-workshop")).Code);
        await using (var db = fixture.CreateContext())
        {
            var latest = await db.Set<EstateOperation>().SingleAsync(x => x.Status == "running");
            Assert.Equal(TimeSpan.FromSeconds(3), latest.ReadyAtUtc - latest.StartedAtUtc);
            Assert.Equal(deadline, (await db.Set<EstateOperation>().SingleAsync(x => x.Id == operationId)).ReadyAtUtc);
        }
    }

    [PostgresFact]
    public async Task OtherMemberCannotClaimOwnersOperation_AndSameCommandRaceChargesOnce()
    {
        var guild = await Create();
        Assert.Equal("OK", (await Cmd("guild-join", guild, owner: Other)).Code);
        var operation = await Cmd("build", "platinum-workshop");
        Assert.Equal("NOT_FOUND", (await Cmd("claim", Data(operation).GetProperty("id").GetString()!, owner: Other)).Code);
        Assert.Equal("OK", (await Cmd("research-select", "gathering-1")).Code);
        var results = await Task.WhenAll(Cmd("research-contribute", "gathering-1", "donation", id: "test-same-race"),
            Cmd("research-contribute", "gathering-1", "donation", id: "test-same-race"));
        Assert.All(results, x => Assert.Equal("OK", x.Code));
        Assert.Single(results, x => x.Replayed);
        await using var db = fixture.CreateContext();
        Assert.Equal(90, (await db.Players.SingleAsync(x => x.Id == Owner)).DonationCoins);
        var state = EstateCommands.Deserialize<GuildResearchState>((await db.Set<Guild>().SingleAsync()).ResearchJson);
        Assert.Equal(1, Assert.Single(state.Progress).Points);
    }

    [PostgresFact]
    public async Task InsufficientFundsAndForeignNode_DoNotChargeOrCreateReceipt()
    {
        await Create();
        Assert.Equal("OK", (await Cmd("research-select", "gathering-1")).Code);
        Assert.Equal("NODE_NOT_FOUND", (await Cmd("research-contribute", "unknown-node", "platinum")).Code);
        await using (var db = fixture.CreateContext())
        {
            (await db.Players.SingleAsync(x => x.Id == Owner)).Platinum = 249;
            await db.SaveChangesAsync();
        }
        Assert.Equal("INSUFFICIENT_RESOURCES", (await Cmd("research-contribute", "gathering-1", "platinum", id: "test-poor")).Code);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(249, (await db.Players.SingleAsync(x => x.Id == Owner)).Platinum);
            Assert.False(await db.CommandReceipts.AnyAsync(x => x.CommandId == "test-poor"));
        }
    }
}
