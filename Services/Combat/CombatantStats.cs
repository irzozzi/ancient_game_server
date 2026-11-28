namespace AncientServer.Services.Combat;

/// <summary>
/// Снимок характеристик бойца на начало боя (задача C02; ai-memory/COMBAT-SPEC.md §3.3–§3.4).
/// Содержит только числа, уже ослабленные долей здоровья: `effectiveStat = fullHealthStat ×
/// healthRatio`, максимальное HP не масштабируется. Ни сущностей БД, ни времени, ни случайности,
/// поэтому снимок считается и проверяется без сервера.
///
/// Участие полей в расчёте обычной атаки (§3.4):
/// <list type="bullet">
/// <item><see cref="Attack"/> — база урона;</item>
/// <item><see cref="Armor"/>/<see cref="MagicResist"/> — защита от физического/магического удара;</item>
/// <item><see cref="Dodge"/> — шанс уклонения защитника;</item>
/// <item><see cref="CritChance"/> — шанс крита атакующего;</item>
/// <item><see cref="AttackSpeed"/> — **только частота** ударов (`interval = 60 / ASPD`, C03),
/// не множитель силы одного удара;</item>
/// <item><see cref="MaxHealth"/>/<see cref="CurrentHealth"/> — здоровье снимка (снятие HP — C03).</item>
/// </list>
/// `CritDamage` в снимок не входит: по решению владельца 01.11.2026 крит — фиксированный ×1.5,
/// поле каталога остаётся в данных, но в расчёте не участвует.
///
/// Вырожденные значения не «зажимаются» молча (T-08): отрицательный удар или защита, шансы вне
/// `[0, 1]` и некорректное здоровье — ошибка профиля.
/// </summary>
public sealed record CombatantStats
{
    public CombatantStats(
        decimal attack,
        decimal attackSpeed,
        decimal armor,
        decimal magicResist,
        decimal dodge,
        decimal critChance,
        decimal maxHealth,
        decimal currentHealth,
        decimal healthRegen = 0m, decimal energyRegen = 0m, decimal energyPerHit = 0m, decimal energyPerDamage = 0m)
    {
        if (attack < 0m) throw new ArgumentOutOfRangeException(nameof(attack));
        if (attackSpeed < 0m) throw new ArgumentOutOfRangeException(nameof(attackSpeed));
        if (armor < 0m) throw new ArgumentOutOfRangeException(nameof(armor));
        if (magicResist < 0m) throw new ArgumentOutOfRangeException(nameof(magicResist));
        if (dodge < 0m || dodge > 1m) throw new ArgumentOutOfRangeException(nameof(dodge));
        if (critChance < 0m || critChance > 1m) throw new ArgumentOutOfRangeException(nameof(critChance));
        if (maxHealth <= 0m) throw new ArgumentOutOfRangeException(nameof(maxHealth));
        if (currentHealth < 0m || currentHealth > maxHealth)
            throw new ArgumentOutOfRangeException(nameof(currentHealth));

        if (healthRegen < 0m) throw new ArgumentOutOfRangeException(nameof(healthRegen));
        if (energyRegen < 0 || energyPerHit < 0 || energyPerDamage < 0) throw new ArgumentOutOfRangeException(nameof(energyRegen));
        EnergyRegen = energyRegen; EnergyPerHit = energyPerHit; EnergyPerDamage = energyPerDamage;
        HealthRegen = healthRegen;
        Attack = attack;
        AttackSpeed = attackSpeed;
        Armor = armor;
        MagicResist = magicResist;
        Dodge = dodge;
        CritChance = critChance;
        MaxHealth = maxHealth;
        CurrentHealth = currentHealth;
    }

    /// <summary>Эффективная сила атаки (полная атака × доля здоровья).</summary>
    public decimal EnergyRegen { get; }
    public decimal EnergyPerHit { get; }
    public decimal EnergyPerDamage { get; }
    public decimal HealthRegen { get; }

    public decimal Attack { get; }

    /// <summary>Эффективная скорость атаки, атак в минуту; задаёт частоту, не силу удара.</summary>
    public decimal AttackSpeed { get; }

    /// <summary>Эффективная физическая защита.</summary>
    public decimal Armor { get; }

    /// <summary>Эффективная магическая защита.</summary>
    public decimal MagicResist { get; }

    /// <summary>Эффективный шанс уклонения, доля от 1.</summary>
    public decimal Dodge { get; }

    /// <summary>Эффективный шанс критического удара, доля от 1.</summary>
    public decimal CritChance { get; }

    /// <summary>Максимальное HP — не масштабируется долей здоровья.</summary>
    public decimal MaxHealth { get; }

    /// <summary>Текущее HP на момент снимка.</summary>
    public decimal CurrentHealth { get; }

    /// <summary>Живой боец — `HP > 0` (COMBAT-SPEC §3.3).</summary>
    public bool IsAlive => CurrentHealth > 0m;

    /// <summary>
    /// Снимок героя: полные характеристики + текущее HP (задача C02, COMBAT-SPEC §3.3).
    /// Ослабление считает <see cref="HeroHealth.Apply"/>; порог входа 10 % здесь не проверяется —
    /// это правило входа в бой (C03), а не свойство снимка.
    /// </summary>
    public static CombatantStats FromHero(HeroStats fullHealth, decimal currentHp)
    {
        var effective = HeroHealth.Apply(fullHealth, currentHp);
        return new CombatantStats(
            attack: effective.Attack,
            attackSpeed: effective.AttackSpeed,
            armor: effective.Armor,
            magicResist: effective.MagicResist,
            dodge: effective.Dodge,
            critChance: effective.CritChance,
            maxHealth: effective.MaxHealth,
            currentHealth: currentHp,
            healthRegen: effective.HealthRegen, energyRegen: effective.EnergyRegen,
            energyPerHit: effective.EnergyPerHit, energyPerDamage: effective.EnergyPerDamage);
    }
}
