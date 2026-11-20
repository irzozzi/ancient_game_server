using AncientServer.Services;

namespace AncientServer.Tests;

public class GuildResearchDomainTests
{
    // Synthetic thresholds only: never used as production balance.
    private static readonly GuildResearchDefinition[] Definitions =
    {
        new("test-a", null, new[] { 2, 3, 1, 1, 1 }),
        new("test-b", "test-a", new[] { 1, 1, 1, 1, 1 })
    };
    private static GuildResearchState Empty() => new("test-guild", null,
        Array.Empty<GuildResearchProgress>(), Array.Empty<GuildResearchReceipt>());

    [Fact]
    public void Threshold_AppliesImmediately_ResetsPoints_AndPreservesPreviousState()
    {
        var initial = GuildResearchDomain.Select(Empty(), Definitions, "test-a").State;
        var first = GuildResearchDomain.Contribute(initial, Definitions, "alice", "1", "test-a");
        var second = GuildResearchDomain.Contribute(first.State, Definitions, "bob", "1", "test-a");
        Assert.Equal(new GuildResearchProgress("test-a", 1, 0), Assert.Single(second.State.Progress));
        Assert.Equal(new GuildResearchProgress("test-a", 0, 1), Assert.Single(first.State.Progress));
        Assert.Empty(initial.Progress);
        var next = GuildResearchDomain.Contribute(second.State, Definitions, "alice", "2", "test-a");
        Assert.Equal(new GuildResearchProgress("test-a", 1, 1), Assert.Single(next.State.Progress));
    }

    [Fact]
    public void ReplayAfterSwitch_DoesNotAddPoint_AndChangedPayloadIsRejected()
    {
        var state = new GuildResearchState("test-guild", "test-a",
            new[] { new GuildResearchProgress("test-a", 3, 0) }, Array.Empty<GuildResearchReceipt>());
        var first = GuildResearchDomain.Contribute(state, Definitions, "alice", "1", "test-a");
        var switched = GuildResearchDomain.Select(first.State, Definitions, "test-b").State;
        var replay = GuildResearchDomain.Contribute(switched, Definitions, "alice", "1", "test-a");
        Assert.True(replay.Replayed);
        Assert.Same(switched, replay.State);
        Assert.Equal("COMMAND_REUSED", GuildResearchDomain.Contribute(switched, Definitions, "alice", "1", "test-b").Code);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(5, true)]
    public void NextNode_RequiresPreviousLevelThree(int level, bool allowed)
    {
        var state = Empty() with { Progress = new[] { new GuildResearchProgress("test-a", level, 0) } };
        Assert.Equal(allowed, GuildResearchDomain.Select(state, Definitions, "test-b").Success);
    }

    [Fact]
    public void FifthLevelClearsActiveNode_AndCannotBeResetOrOverfilled()
    {
        var state = Empty() with { ActiveNodeId = "test-a", Progress = new[] { new GuildResearchProgress("test-a", 4, 0) } };
        var result = GuildResearchDomain.Contribute(state, Definitions, "alice", "1", "test-a");
        Assert.Null(result.State.ActiveNodeId);
        Assert.Equal(5, Assert.Single(result.State.Progress).Level);
        Assert.Equal("MAX_LEVEL", GuildResearchDomain.Select(result.State, Definitions, "test-a").Code);
        Assert.True(GuildResearchDomain.Contribute(result.State, Definitions, "alice", "1", "test-a").Replayed);
        Assert.Equal("MAX_LEVEL", GuildResearchDomain.Contribute(result.State, Definitions, "alice", "2", "test-a").Code);
    }

    [Fact]
    public void InactiveOrUnknownNode_CannotReceivePoints()
    {
        Assert.Equal("NODE_NOT_ACTIVE", GuildResearchDomain.Contribute(Empty(), Definitions, "alice", "1", "test-a").Code);
        Assert.Equal("NODE_NOT_FOUND", GuildResearchDomain.Select(Empty(), Definitions, "missing").Code);
    }

    [Fact]
    public void InvalidDefinitionsAndState_FailClosed()
    {
        Assert.Throws<ArgumentException>(() => GuildResearchDomain.Select(Empty(),
            new[] { new GuildResearchDefinition("x", "x", new[] { 1, 1, 1, 1, 1 }) }, "x"));
        Assert.Throws<ArgumentException>(() => GuildResearchDomain.Select(Empty(),
            new[] { new GuildResearchDefinition("x", null, new[] { 1, 0, 1, 1, 1 }) }, "x"));
        Assert.Throws<ArgumentException>(() => GuildResearchDomain.Select(Empty() with
            { Progress = new[] { new GuildResearchProgress("test-a", 0, 2) } }, Definitions, "test-a"));
        Assert.Throws<ArgumentException>(() => GuildResearchDomain.Select(Empty() with
            { Progress = new[] { new GuildResearchProgress("test-b", 1, 0) } }, Definitions, "test-a"));
    }
}
