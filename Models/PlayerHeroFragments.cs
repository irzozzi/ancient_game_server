namespace AncientServer.Models;

// Fragments of this specific owned character, not a shared pool across rarities.
public sealed class PlayerHeroFragments
{
    public string HeroId { get; set; } = string.Empty;
    public int Amount { get; set; }
}
