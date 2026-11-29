namespace AncientServer.Models;

// CODEX E: durable snapshots. Never recompute a running operation from patched content.
public sealed class EstateOperation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OwnerId { get; set; } = "";
    public string EstateId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string RoomKind { get; set; } = "";
    public int TargetLevel { get; set; }
    public string Status { get; set; } = "running";
    public DateTime StartedAtUtc { get; set; }
    public DateTime ReadyAtUtc { get; set; }
    public string SnapshotJson { get; set; } = "";
}

public sealed class RoomProduction
{
    public string RoomId { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string Resource { get; set; } = "";
    public decimal Buffer { get; set; }
    public decimal PerHour { get; set; }
    public int BufferCapacity { get; set; }
    public DateTime AccruedAtUtc { get; set; }
    public string ContentVersion { get; set; } = "";
}

public sealed class EstateInventory
{
    public string OwnerId { get; set; } = "";
    public string Item { get; set; } = "";
    public int Amount { get; set; }
}

public sealed class Guild
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public string Announcement { get; set; } = "";
    public string ResearchJson { get; set; } = "";
}

public sealed class GuildMembership
{
    public string PlayerId { get; set; } = "";
    public string GuildId { get; set; } = "";
    public string Role { get; set; } = "member";
    public DateTime? JoinedAtUtc { get; set; }
}
