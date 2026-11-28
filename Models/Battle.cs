namespace AncientServer.Models;

// CODEX C05/C06: durable state; never send PlannedResultJson/Seed to a running battle's client.
public sealed class Battle
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PlayerId { get; set; } = string.Empty;
    public string? DefendingPlayerId { get; set; }
    public string CommandId { get; set; } = string.Empty;
    public string SquadId { get; set; } = string.Empty;
    public int CityId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
    public bool Cancelled { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime ReadyAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public string SnapshotJson { get; set; } = string.Empty;
    public string PlannedResultJson { get; set; } = string.Empty;
    public string? FinalResultJson { get; set; }
    public string ProfileId { get; set; } = "dev.combat.v1";
}

public sealed class HeroCombatHealth
{
    public string HeroId { get; set; } = string.Empty;
    public decimal Health { get; set; }
    public decimal MaxHealthAtSave { get; set; }
}

// Test rewards never enter real economy. Replaced only after game rules are approved.
public sealed class CombatTestWallet
{
    public string PlayerId { get; set; } = string.Empty;
    public long Tokens { get; set; }
}
