namespace AncientServer.Models;

// Selected defending squads per city, bounded by the garrison level. A marching squad remains
// selected but is absent from defence until it returns.
public sealed class CityGarrison
{
    public int CityId { get; set; }
    public string OwnerId { get; set; } = "";
    public string SquadId { get; set; } = "";
    public string AdditionalSquadIdsJson { get; set; } = "[]";
}

// Includes defenders as well as attackers. A hero cannot march/heal/develop/change roster
// while its frozen battle snapshot is active, even when another player started the fight.
public sealed class BattleReservation
{
    public string HeroId { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string BattleId { get; set; } = "";
}
