namespace AncientServer.Services.Combat;

/// <summary>
/// Выбор цели обычной атаки (задача C03; ai-memory/COMBAT-SPEC.md §5.1–§5.3).
/// Порядок приоритетов — решение владельца 01.11.2026:
/// <list type="number">
/// <item>сначала живой (`HP &gt; 0`) противник <b>переднего ряда</b> с наименьшим <b>текущим HP</b>;</item>
/// <item>пока в переднем ряду есть живые, задний ряд не выбирается;</item>
/// <item>«меньшее HP» — абсолютное количество, не процент;</item>
/// <item>равные значения разрешаются стабильно: меньшая позиция, затем `fighterId` (ordinal);
/// случайность в выборе цели не используется.</item>
/// </list>
/// Порог входа 10 % в выборе цели не участвует (§5.1): внутри боя выбывает только боец с `HP = 0`.
/// </summary>
public static class CombatTargeting
{
    /// <summary>
    /// Выбирает цель для удара по стороне <paramref name="defenderSide"/>. Возвращает `null`,
    /// если у стороны не осталось живых бойцов: удар тогда пропускается и не переносится на будущее
    /// (COMBAT-SPEC §5.2).
    /// </summary>
    /// <param name="fighters">Все бойцы боя обеих сторон; порядок перечисления не влияет на выбор.</param>
    /// <param name="defenderSide">Сторона, среди бойцов которой ищется цель.</param>
    /// <param name="currentHealth">Текущее HP бойца на момент выбора (на снапшоте такта, §4.2).</param>
    public static CombatFighter? Select(
        IReadOnlyList<CombatFighter> fighters,
        CombatSide defenderSide,
        Func<CombatFighter, decimal> currentHealth)
    {
        ArgumentNullException.ThrowIfNull(fighters);
        ArgumentNullException.ThrowIfNull(currentHealth);
        if (!Enum.IsDefined(defenderSide)) throw new ArgumentOutOfRangeException(nameof(defenderSide));

        CombatFighter? best = null;
        decimal bestHealth = 0m;

        foreach (var fighter in fighters)
        {
            ArgumentNullException.ThrowIfNull(fighter, nameof(fighters));
            if (fighter.Side != defenderSide) continue;

            decimal health = currentHealth(fighter);
            if (health < 0m || health > fighter.Stats.MaxHealth)
                throw new ArgumentOutOfRangeException(nameof(currentHealth));

            if (health <= 0m) continue; // выбывший боец целью не становится (§3.3)
            if (best is null || IsBetter(fighter, health, best, bestHealth))
            {
                best = fighter;
                bestHealth = health;
            }
        }

        return best;
    }

    /// <summary>
    /// Сравнение кандидата с текущей целью по §5.1 и §5.3. Передний ряд приоритетнее заднего
    /// независимо от HP; внутри ряда — меньшее текущее HP, затем меньшая позиция, затем `fighterId`.
    /// </summary>
    private static bool IsBetter(
        CombatFighter candidate,
        decimal candidateHealth,
        CombatFighter current,
        decimal currentHealth)
    {
        bool candidateFront = candidate.Row == CombatRow.Front;
        bool currentFront = current.Row == CombatRow.Front;
        if (candidateFront != currentFront) return candidateFront;

        if (candidateHealth != currentHealth) return candidateHealth < currentHealth;
        if (candidate.Position != current.Position) return candidate.Position < current.Position;

        return string.CompareOrdinal(candidate.FighterId, current.FighterId) < 0;
    }
}
