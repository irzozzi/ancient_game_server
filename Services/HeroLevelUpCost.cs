namespace AncientServer.Services;

internal readonly record struct HeroLevelCost(int TargetLevel, int ShardTier, int Shards,
    int Badges, int Fragments = 0, bool IsProvisional = false);

/// <summary>
/// Versioned costs from workbook through220; owner-authorized extrapolation221..250.
/// Provenance and growth policy: Content/hero-content-sources.json.
/// </summary>
internal static class HeroLevelUpCost
{
    public const int MinTargetLevel = 2;
    // This overload is rarity-independent; 101+ must use TryGetForHero.
    public const int MaxTargetLevel = 100;
    public static bool TryGet(int targetLevel, out HeroLevelCost cost)
    {
        cost = default;
        if (targetLevel < MinTargetLevel || targetLevel > MaxTargetLevel) return false;
        var row = HeroContent.Costs.Single(c => c.TargetLevel == targetLevel);
        cost = new HeroLevelCost(targetLevel, row.ShardTier, row.Shards, row.Badges);
        return true;
    }
    public static bool TryGetForHero(int targetLevel, string templateId, int templateVersion, out HeroLevelCost cost)
    {
        if (targetLevel <= MaxTargetLevel) return TryGet(targetLevel, out cost);
        cost = default;
        if (targetLevel > 250 || targetLevel < MinTargetLevel) return false;
        var template = HeroContent.Find(templateId, templateVersion);
        if (template is null) return false;
        var row = HeroContent.Costs.Single(c => c.TargetLevel == targetLevel);
        cost = new HeroLevelCost(targetLevel, row.ShardTier, row.Shards, row.Badges,
            row.FragmentsByRarity[template.Rarity - 1], row.IsProvisional);
        return true;
    }
    public static int ShardTierFor(int targetLevel)
    {
        if (!TryGet(targetLevel, out var cost)) throw new ArgumentOutOfRangeException(nameof(targetLevel));
        return cost.ShardTier;
    }
}
