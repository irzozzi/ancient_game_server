namespace AncientServer.Services;

/// <summary>
/// E07-01: pure transition only. The caller must authenticate membership/role and atomically
/// persist state, wallet debit and command receipt under a guild lock (E07-02).
/// Definitions come from validated content; this file supplies no production balance.
/// </summary>
internal sealed record GuildResearchDefinition(string Id, string? PredecessorId,
    IReadOnlyList<int> PointsPerLevel);

internal sealed record GuildResearchProgress(string NodeId, int Level, int Points);
internal sealed record GuildResearchReceipt(string ActorId, string CommandId, string NodeId);
internal sealed record GuildResearchState(string GuildId, string? ActiveNodeId,
    IReadOnlyList<GuildResearchProgress> Progress, IReadOnlyList<GuildResearchReceipt> Receipts);
internal sealed record GuildResearchResult(string Code, GuildResearchState State, bool Replayed = false)
{
    public bool Success => Code == "OK";
}

internal static class GuildResearchDomain
{
    public static GuildResearchResult Select(GuildResearchState state,
        IReadOnlyList<GuildResearchDefinition> definitions, string nodeId)
    {
        Validate(state, definitions);
        var node = definitions.SingleOrDefault(x => x.Id == nodeId);
        if (node is null) return new("NODE_NOT_FOUND", state);
        if (Get(state, nodeId).Level == 5) return new("MAX_LEVEL", state);
        if (node.PredecessorId is not null && Get(state, node.PredecessorId).Level < 3)
            return new("PREDECESSOR_REQUIRED", state);
        return new("OK", state with { ActiveNodeId = nodeId });
    }

    /// <summary>One accepted command adds exactly one point; no timer or manual claim.</summary>
    public static GuildResearchResult Contribute(GuildResearchState state,
        IReadOnlyList<GuildResearchDefinition> definitions, string actorId, string commandId, string nodeId)
    {
        Validate(state, definitions);
        if (string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(commandId) || commandId.Length > 64)
            return new("INVALID_COMMAND", state);
        // Replay precedes active-node checks: a successful old request stays successful after switching.
        var receipt = state.Receipts.SingleOrDefault(x => x.ActorId == actorId && x.CommandId == commandId);
        if (receipt is not null)
            return receipt.NodeId == nodeId ? new("OK", state, true) : new("COMMAND_REUSED", state);
        var selected = Select(state, definitions, nodeId);
        if (!selected.Success) return selected;
        if (state.ActiveNodeId != nodeId) return new("NODE_NOT_ACTIVE", state);
        var definition = definitions.Single(x => x.Id == nodeId);
        var current = Get(state, nodeId);
        var points = current.Points + 1;
        var advanced = points == definition.PointsPerLevel[current.Level];
        var next = new GuildResearchProgress(nodeId, current.Level + (advanced ? 1 : 0), advanced ? 0 : points);
        return new("OK", state with
        {
            ActiveNodeId = next.Level == 5 ? null : nodeId,
            Progress = Array.AsReadOnly(state.Progress.Where(x => x.NodeId != nodeId).Append(next).ToArray()),
            Receipts = Array.AsReadOnly(state.Receipts.Append(new GuildResearchReceipt(actorId, commandId, nodeId)).ToArray())
        });
    }

    private static GuildResearchProgress Get(GuildResearchState state, string nodeId) =>
        state.Progress.SingleOrDefault(x => x.NodeId == nodeId) ?? new(nodeId, 0, 0);

    private static void Validate(GuildResearchState state, IReadOnlyList<GuildResearchDefinition> definitions)
    {
        if (string.IsNullOrWhiteSpace(state.GuildId) || definitions.Count == 0 ||
            definitions.Any(x => string.IsNullOrWhiteSpace(x.Id) || x.PointsPerLevel.Count != 5 || x.PointsPerLevel.Any(p => p <= 0)) ||
            definitions.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != definitions.Count)
            throw new ArgumentException("Invalid research definitions or guild.");
        var byId = definitions.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var node in definitions)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { node.Id };
            var previous = node.PredecessorId;
            while (previous is not null)
            {
                if (!visited.Add(previous) || !byId.TryGetValue(previous, out var parent))
                    throw new ArgumentException("Missing or cyclic research prerequisite.");
                previous = parent.PredecessorId;
            }
        }
        if (state.Progress.Select(x => x.NodeId).Distinct(StringComparer.Ordinal).Count() != state.Progress.Count ||
            state.Receipts.Select(x => (x.ActorId, x.CommandId)).Distinct().Count() != state.Receipts.Count ||
            state.Receipts.Any(x => string.IsNullOrWhiteSpace(x.ActorId) || string.IsNullOrWhiteSpace(x.CommandId) ||
                x.CommandId.Length > 64 || !byId.ContainsKey(x.NodeId)))
            throw new ArgumentException("Invalid research state.");
        foreach (var progress in state.Progress)
        {
            if (!byId.TryGetValue(progress.NodeId, out var node) || progress.Level is < 0 or > 5 || progress.Points < 0 ||
                (progress.Level == 5 ? progress.Points != 0 : progress.Points >= node.PointsPerLevel[progress.Level]))
                throw new ArgumentException("Invalid research progress.");
            if ((progress.Level > 0 || progress.Points > 0) && node.PredecessorId is not null && Get(state, node.PredecessorId).Level < 3)
                throw new ArgumentException("Research progressed before prerequisite.");
        }
        if (state.ActiveNodeId is not null && (!byId.ContainsKey(state.ActiveNodeId) || Get(state, state.ActiveNodeId).Level == 5 ||
            (byId[state.ActiveNodeId].PredecessorId is string parentId && Get(state, parentId).Level < 3)))
            throw new ArgumentException("Invalid active research.");
    }
}
