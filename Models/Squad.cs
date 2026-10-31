namespace AncientServer.Models;

// A shared roster for every activity. Provisioning/count unlocks belong to buildings (E02).
public sealed class Squad
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PlayerId { get; set; } = string.Empty;
}

public sealed class SquadMember
{
    public string SquadId { get; set; } = string.Empty;
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerHeroId { get; set; } = string.Empty;
    public int Position { get; set; }
}
