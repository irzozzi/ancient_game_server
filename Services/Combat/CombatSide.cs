namespace AncientServer.Services.Combat;

/// <summary>
/// Сторона боя (задача C03; ai-memory/COMBAT-SPEC.md §7.4). Отряд игрока передаётся как
/// <see cref="Attacker"/>, противник лагеря/подземелья — как <see cref="Defender"/>; имена сторон
/// совпадают с исходами боя, поэтому в журнале и результате они однозначны.
/// </summary>
public enum CombatSide
{
    /// <summary>Сторона игрока (отряд).</summary>
    Attacker = 1,

    /// <summary>Сторона противника (мобы лагеря/подземелья).</summary>
    Defender = 2,
}

/// <summary>Ряд бойца (COMBAT-SPEC §3.1, §5.1).</summary>
public enum CombatRow
{
    /// <summary>Передний ряд — позиции 1–3.</summary>
    Front = 1,

    /// <summary>Задний ряд — позиции 4–5.</summary>
    Back = 2,
}

/// <summary>
/// Расстановка 3+2, утверждённая владельцем 01.11.2026: **три передних места и два задних**
/// (COMBAT-SPEC §3.1). Техническая нумерация слотов: позиции 1–3 — передний ряд, 4–5 — задний.
/// Прежнее предположение «2+3» не применяется.
/// </summary>
public static class CombatFormation
{
    /// <summary>Вместимость отряда — 5 слотов (H05, COMBAT-SPEC §3.1).</summary>
    public const int Capacity = 5;

    /// <summary>Размер переднего ряда — 3 места.</summary>
    public const int FrontRowSize = 3;

    /// <summary>Размер заднего ряда — 2 места.</summary>
    public const int BackRowSize = 2;

    /// <summary>Ряд по номеру позиции; позиции вне 1–5 — ошибка вызывающего кода.</summary>
    public static CombatRow RowOf(int position) => position switch
    {
        >= 1 and <= FrontRowSize => CombatRow.Front,
        > FrontRowSize and <= Capacity => CombatRow.Back,
        _ => throw new ArgumentOutOfRangeException(nameof(position)),
    };

    /// <summary>Боец на позиции 1–3 стоит в переднем ряду (цель первого приоритета, §5.1).</summary>
    public static bool IsFrontRow(int position) => RowOf(position) == CombatRow.Front;

    /// <summary>Противоположная сторона боя.</summary>
    public static CombatSide Opposite(CombatSide side) => side switch
    {
        CombatSide.Attacker => CombatSide.Defender,
        CombatSide.Defender => CombatSide.Attacker,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };
}

/// <summary>
/// Время боя (COMBAT-SPEC §4.1). `ASPD` в книге — атак в минуту, поэтому интервал между ударами
/// `interval = 60 / ASPD` секунд. Время k-го удара считается умножением `t_k = k × interval`,
/// а не накоплением суммы: накопление даёт дрейф `decimal` и разные времена у бойцов с равным ASPD.
/// </summary>
public static class CombatTiming
{
    /// <summary>Секунд в минуте — база пересчёта `ASPD` в интервал.</summary>
    public const decimal SecondsPerMinute = 60m;

    /// <summary>
    /// Интервал между ударами в секундах. `ASPD ≤ 0` — боец не атакует вообще, интервал не определён
    /// и возвращается `0` (COMBAT-SPEC §4.6, T-08); ошибкой профиля это не считается, потому что
    /// нулевая скорость допустима в данных и означает «нет ударов».
    /// </summary>
    public static decimal AttackIntervalSeconds(decimal attackSpeed)
    {
        if (attackSpeed < 0m) throw new ArgumentOutOfRangeException(nameof(attackSpeed));
        return attackSpeed == 0m ? 0m : SecondsPerMinute / attackSpeed;
    }

    /// <summary>Боец с `ASPD > 0` создаёт события атаки; при `ASPD = 0` событий нет.</summary>
    public static bool AttacksAtAll(decimal attackSpeed)
    {
        if (attackSpeed < 0m) throw new ArgumentOutOfRangeException(nameof(attackSpeed));
        return attackSpeed > 0m;
    }
}
