namespace AncientServer.Services;

// Pure projection from full-health stats. MaxHealth is never recursively scaled.
public sealed record EffectiveHeroStats(HeroStats FullHealth, decimal HealthRatio)
{
    public decimal MaxHealth => FullHealth.Health;
    public bool CanFight => HealthRatio >= 0.10m;
    public decimal Attack => FullHealth.Attack * HealthRatio;
    public decimal AttackSpeed => FullHealth.AttackSpeed * HealthRatio;
    public decimal CritChance => FullHealth.CritChance * HealthRatio;
    public decimal CritDamage => FullHealth.CritDamage * HealthRatio;
    public decimal Armor => FullHealth.Armor * HealthRatio;
    public decimal MagicResist => FullHealth.MagicResist * HealthRatio;
    public decimal Dodge => FullHealth.Dodge * HealthRatio;
    public decimal HealthRegen => FullHealth.HealthRegen * HealthRatio;
    public decimal EnergyRegen => FullHealth.EnergyRegen * HealthRatio;
    public decimal EnergyPerHit => FullHealth.EnergyPerHit * HealthRatio;
    public decimal EnergyPerDamage => FullHealth.EnergyPerDamage * HealthRatio;
    public decimal Power => FullHealth.Power * HealthRatio;
}

public static class HeroHealth
{
    public static EffectiveHeroStats Apply(HeroStats fullHealth, decimal currentHp)
    {
        if (fullHealth.Health <= 0) throw new ArgumentOutOfRangeException(nameof(fullHealth));
        if (currentHp < 0 || currentHp > fullHealth.Health)
            throw new ArgumentOutOfRangeException(nameof(currentHp));
        return new EffectiveHeroStats(fullHealth, currentHp / fullHealth.Health);
    }
}
