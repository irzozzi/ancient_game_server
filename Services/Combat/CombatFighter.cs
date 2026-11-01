namespace AncientServer.Services.Combat;

/// <summary>
/// Боец в бою (задача C03; ai-memory/COMBAT-SPEC.md §3.1, §3.3): неизменяемая часть состояния —
/// сторона, позиция слота, идентификатор и снимок характеристик на начало боя. Текущее HP во время
/// боя меняется не здесь, а в состоянии симулятора, поэтому один и тот же экземпляр можно
/// использовать в повторных прогонах с другим seed без «залипания» результата (§8.1).
///
/// Класс, а не `record`: равенство по ссылке делает бойца однозначным ключом в состоянии боя
/// (одинаковые числа у двух бойцов не должны сливаться).
/// </summary>
public sealed class CombatFighter
{
    /// <summary>
    /// Создаёт бойца по готовому снимку характеристик. Позиция задаётся слотом 1–5 (§3.1),
    /// сторона — параметром, потому что один и тот же набор чисел может быть и отрядом, и мобом.
    /// </summary>
    /// <param name="side">Сторона боя.</param>
    /// <param name="position">Номер слота 1–5: 1–3 — передний ряд, 4–5 — задний.</param>
    /// <param name="fighterId">Идентификатор для журнала (герой или моб); пустой запрещён.</param>
    /// <param name="stats">Снимок характеристик на начало боя (эффективные значения).</param>
    public CombatFighter(CombatSide side, int position, string fighterId, CombatantStats stats, DamageType? damageType = null)
    {
        if (!Enum.IsDefined(side)) throw new ArgumentOutOfRangeException(nameof(side));
        CombatFormation.RowOf(position); // проверка диапазона 1–5
        if (string.IsNullOrWhiteSpace(fighterId))
            throw new ArgumentException("Идентификатор бойца обязателен для журнала.", nameof(fighterId));
        ArgumentNullException.ThrowIfNull(stats);

        // Боец с нулевым HP не вступает в бой: «пустой» участник — отказ во входе, а не «бой
        // вхолостую» (COMBAT-SPEC §4.6). Выбытие внутри боя считается симулятором.
        if (!stats.IsAlive)
            throw new ArgumentException("Боец с HP = 0 не вступает в бой (COMBAT-SPEC §4.6).", nameof(stats));

        if (damageType is not null && !Enum.IsDefined(damageType.Value))
            throw new ArgumentOutOfRangeException(nameof(damageType));
        DamageType = damageType;
        Side = side;
        Position = position;
        FighterId = fighterId;
        Stats = stats;
    }

    /// <summary>Сторона боя.</summary>
    public DamageType? DamageType { get; }

    public CombatSide Side { get; }

    /// <summary>Номер слота 1–5.</summary>
    public int Position { get; }

    /// <summary>Идентификатор источника (герой/моб) для журнала и сортировки равенств (§5.3).</summary>
    public string FighterId { get; }

    /// <summary>Снимок характеристик на начало боя; в бою не пересчитывается (§3.3).</summary>
    public CombatantStats Stats { get; }

    /// <summary>Ряд бойца по номеру позиции: 1–3 — передний, 4–5 — задний (§3.1).</summary>
    public CombatRow Row => CombatFormation.RowOf(Position);

    /// <summary>
    /// Интервал между ударами `60 / ASPD` секунд (§4.1); `ASPD = 0` даёт `0` — боец не атакует.
    /// Считается один раз по снимку и внутри боя не меняется.
    /// </summary>
    public decimal AttackInterval => CombatTiming.AttackIntervalSeconds(Stats.AttackSpeed);

    /// <summary>Боец создаёт события атаки (`ASPD > 0`).</summary>
    public bool AttacksAtAll => CombatTiming.AttacksAtAll(Stats.AttackSpeed);

    /// <summary>
    /// Боец-герой для боя: порог входа **HP &gt; 10 %** (решение владельца 01.11.2026,
    /// COMBAT-SPEC §3.3, пример E7). При HP ≤ 10 % герой в бой не допускается — здесь отказ,
    /// а не «бой с нулевыми статами»; включает ли игрок такого героя в отряд или получает отказ
    /// целиком, решает вызывающий код (C05/C06) по правилам входа.
    /// Ослабление характеристик считает <see cref="HeroHealth.Apply"/>.
    /// </summary>
    public static CombatFighter FromHero(
        CombatSide side,
        int position,
        string fighterId,
        HeroStats fullHealth,
        decimal currentHp)
    {
        ArgumentNullException.ThrowIfNull(fullHealth);

        var effective = HeroHealth.Apply(fullHealth, currentHp);
        if (!effective.CanFight)
            throw new ArgumentOutOfRangeException(
                nameof(currentHp),
                "Герой с HP ≤ 10 % не вступает в бой (COMBAT-SPEC §3.3).");

        return new CombatFighter(side, position, fighterId, CombatantStats.FromHero(fullHealth, currentHp));
    }
}
