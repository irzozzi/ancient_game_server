namespace AncientServer.Services.Combat;

/// <summary>
/// Тип урона удара (C02). Владелец задал только соответствие «физический → Armor,
/// магический → MagicResist» (C01-OWNER-DECISIONS-20261101.md). Обычная атака всех классов
/// считается физической — это техническое предложение T-07, вопрос Q5 остаётся открытым,
/// поэтому тип передаётся параметром вызова, а не зашит в расчёт.
/// </summary>
public enum DamageType
{
    /// <summary>Физический урон: защита — <see cref="CombatantStats.Armor"/>.</summary>
    Physical = 1,

    /// <summary>Магический урон: защита — <see cref="CombatantStats.MagicResist"/>.</summary>
    Magical = 2,
}

/// <summary>
/// Результат одного удара обычной атаки (C02). Снятое HP здесь не считается: за такт несколько
/// ударов одной стороны складываются и один раз ограничиваются HP цели (COMBAT-SPEC §4.2, C03).
/// </summary>
/// <param name="Dodged">Защитник уклонился: урон 0, крит не бросался.</param>
/// <param name="Critical">Удар критический (множитель 1.5 уже применён к <paramref name="Damage"/>).</param>
/// <param name="Damage">Рассчитанный сырой урон до ограничения здоровьем цели, без округления.</param>
public readonly record struct CombatAttackResult(bool Dodged, bool Critical, decimal Damage)
{
    /// <summary>Удар попал в цель (не был уклонён).</summary>
    public bool Hit => !Dodged;
}

/// <summary>
/// Расчёт обычной атаки (задача C02): формула владельца 01.11.2026, фиксированный крит ×1.5,
/// порядок проверок «уклонение → крит → защита» (COMBAT-SPEC §6, технические предложения
/// T-02/T-04/T-07/T-08). Чистая математика: ни БД, ни времени, ни системного генератора —
/// все броски идут через <see cref="CombatRandom"/>.
/// </summary>
public static class CombatDamage
{
    /// <summary>
    /// `K = 100` — **временный** коэффициент формулы урона, не итоговый баланс
    /// (C01-OWNER-DECISIONS-20261101.md). Менять значение без решения владельца нельзя.
    /// </summary>
    public const decimal K = 100m;

    /// <summary>
    /// Фиксированный множитель успешного крита (решение владельца 01.11.2026). Не масштабируется
    /// по HP и не заменяется на `1 + CritDamage`; поле `CritDamage` в данных остаётся.
    /// </summary>
    public const decimal CriticalMultiplier = 1.5m;

    /// <summary>
    /// Защита, которая применяется к удару данного типа (COMBAT-SPEC §6.1).
    /// </summary>
    public static decimal DefenseOf(CombatantStats defender, DamageType damageType)
    {
        ArgumentNullException.ThrowIfNull(defender);
        return damageType switch
        {
            DamageType.Physical => defender.Armor,
            DamageType.Magical => defender.MagicResist,
            _ => throw new ArgumentOutOfRangeException(nameof(damageType)),
        };
    }

    /// <summary>
    /// Урон до округления: `attack × K / (K + defense)` (COMBAT-SPEC §6.1). Расчёт идёт в
    /// `decimal` без промежуточного округления (T-04), результат всегда `>= 0`, потому что
    /// отрицательные удары и защита — ошибка профиля (T-08), а `K > 0`.
    /// </summary>
    public static decimal CalculateDamage(decimal attack, decimal defense)
    {
        if (attack < 0m) throw new ArgumentOutOfRangeException(nameof(attack));
        if (defense < 0m) throw new ArgumentOutOfRangeException(nameof(defense));

        return attack * K / (K + defense);
    }

    /// <summary>
    /// Разрешает один удар обычной атаки (COMBAT-SPEC §6.2):
    /// <list type="number">
    /// <item>уклонение защитника — при промахе урон 0 и крит **не бросается** (поток случайных
    /// чисел фиксирован, лишний бросок сломал бы воспроизводимость);</item>
    /// <item>крит атакующего — успех умножает рассчитанный урон на <see cref="CriticalMultiplier"/>;</item>
    /// <item>урон по <see cref="CalculateDamage"/> с защитой выбранного типа.</item>
    /// </list>
    /// Атакующий по мёртвой цели — ошибка вызывающего кода: выбор живой цели делает C03 (§5).
    /// </summary>
    public static CombatAttackResult Resolve(
        CombatantStats attacker,
        CombatantStats defender,
        DamageType damageType,
        CombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(defender);
        ArgumentNullException.ThrowIfNull(random);

        if (!Enum.IsDefined(damageType)) throw new ArgumentOutOfRangeException(nameof(damageType));

        if (random.RollBelow(defender.Dodge))
            return new CombatAttackResult(Dodged: true, Critical: false, Damage: 0m);

        decimal damage = CalculateDamage(attacker.Attack, DefenseOf(defender, damageType));
        bool critical = random.RollBelow(attacker.CritChance);
        if (critical) damage *= CriticalMultiplier;

        return new CombatAttackResult(Dodged: false, Critical: critical, Damage: damage);
    }
}
