namespace AncientServer.Models;

// Server-owned journey. Locations and deadlines cannot be supplied by the client.
public sealed class March
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OwnerId { get; set; } = "";
    public string SquadId { get; set; } = "";
    public int OriginCityId { get; set; }
    public int TargetCityId { get; set; }
    public string Kind { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string CommandId { get; set; } = "";
    public string Status { get; set; } = "outbound";
    public bool Active { get; set; } = true;
    public DateTime StartedAtUtc { get; set; }
    public DateTime ArrivesAtUtc { get; set; }
    public DateTime? ReturnedAtUtc { get; set; }
    public string? BattleId { get; set; }
    public long TravelTicks { get; set; }
    public decimal GatheringSpeedBonus { get; set; }
    public string? CargoResource { get; set; }
    public int CargoAmount { get; set; }
    public string? ResultCode { get; set; }
    public string BalanceVersion { get; set; } = "march.provisional.v1";
}
