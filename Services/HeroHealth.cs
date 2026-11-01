namespace AncientServer.Services;

// Pure projection from full-health stats. MaxHealth is never recursively scaled.
public sealed record EffectiveHeroStats(HeroStats FullHealth, decimal HealthRatio)
{
    public decimal MaxHealth => FullHealth.Health;

    /// <summary>
    /// Допуск к бою — **HP &gt; 10 %** (решение владельца 01.11.2026, ai-memory/COMBAT-SPEC.md §3.3,
    /// пример E7). Ровно 10 % — уже не допуск: прежнее условие `>= 0.10m` расходилось с принятой
    /// версией спецификации и исправлено в C03. Порог действует только на вход в бой; пересечение
    /// 10 % внутри боя героя не выводит — выбывает он только при HP = 0.
    /// </summary>
    public bool CanFight => HealthRatio > 0.10m;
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
