namespace AncientServer.Services.Combat;

/// <summary>
/// Исход боя (задача C03; ai-memory/COMBAT-SPEC.md §7). Состав полей задан спецификацией;
/// имена DTO для API — зона C05/C06.
/// </summary>
public enum CombatOutcome
{
    /// <summary>Победа стороны игрока: у противника не осталось живых, либо больше снятого HP на таймере.</summary>
    AttackerWin = 1,

    /// <summary>Победа противника по тем же правилам.</summary>
    DefenderWin = 2,

    /// <summary>Равный снятый урон на таймере 120 с (в том числе `0 = 0`) — ничья (§7.1).</summary>
    Draw = 3,

    /// <summary>Обе стороны выбыли в одном такте — «оба проиграли», не ничья (§7.2).</summary>
    BothLose = 4,
}

/// <summary>
/// Одно событие журнала — удар бойца по выбранной цели в такте <paramref name="TimeSeconds"/>
/// (COMBAT-SPEC §4.2, §7.4). Промах фиксируется событием с нулевым уроном (§6.4).
/// </summary>
/// <param name="TimeSeconds">Время такта `t_k = k × interval`, `decimal` без округления.</param>
/// <param name="Side">Сторона атакующего.</param>
/// <param name="Position">Позиция атакующего (слот 1–5).</param>
/// <param name="FighterId">Идентификатор атакующего.</param>
/// <param name="TargetSide">Сторона цели (всегда противоположная).</param>
/// <param name="TargetPosition">Позиция цели (слот 1–5).</param>
/// <param name="TargetFighterId">Идентификатор цели.</param>
/// <param name="Dodged">Защитник уклонился: урон 0, крит не бросался (§6.2).</param>
/// <param name="Critical">Удар критический (множитель 1.5 уже в <paramref name="RawDamage"/>).</param>
/// <param name="RawDamage">Рассчитанный сырой урон удара до ограничения здоровьем цели.</param>
/// <param name="AppliedDamage">
/// Журнальная разбивка фактически снятого HP цели по ударам такта в порядке (сторона, позиция,
/// `fighterId`). Сумма по цели равна `min(суммарный сырой урон, HP цели на снапшоте)`, то есть
/// избыточный урон в счёт не идёт (§4.2, §7.3). На HP, исход и суммарный урон стороны разбивка
/// не влияет — она нужна только для читаемого журнала.
/// </param>
public readonly record struct CombatEvent(
    decimal TimeSeconds,
    CombatSide Side,
    int Position,
    string FighterId,
    CombatSide TargetSide,
    int TargetPosition,
    string TargetFighterId,
    bool Dodged,
    bool Critical,
    decimal RawDamage,
    decimal AppliedDamage,
    string? EffectId = null,
    decimal AppliedHealing = 0m, int Wave = 1);

/// <summary>Итоговое состояние бойца после боя (COMBAT-SPEC §7.4): HP, переносимое в следующий бой.</summary>
/// <param name="Side">Сторона бойца.</param>
/// <param name="Position">Позиция слота 1–5.</param>
/// <param name="FighterId">Идентификатор источника.</param>
/// <param name="Health">Оставшееся HP (не ниже 0), без округления (T-04).</param>
public readonly record struct CombatFinalState(CombatSide Side, int Position, string FighterId, decimal Health, int Wave = 1);

/// <summary>
/// Результат боя одного отряда (задача C03; COMBAT-SPEC §7.4, §8). Одинаковый вход и одинаковый
/// seed дают то же самый результат и тот же журнал (§8.1) — это проверяется тестами.
/// </summary>
/// <param name="Outcome">Исход боя.</param>
/// <param name="DurationSeconds">Модельное время завершения: такт выбывания стороны либо 120 с таймера.</param>
/// <param name="AttackerDamage">Фактически снятое HP стороны игрока (без overkill, §7.3).</param>
/// <param name="DefenderDamage">Фактически снятое HP противника.</param>
/// <param name="FinalStates">Итоговое HP каждого бойца.</param>
/// <param name="Events">Журнал тактов в порядке (сторона, позиция, `fighterId`).</param>
/// <param name="Seed">Seed, с которым бой был рассчитан (сохраняет сервер, §8.3).</param>
/// <param name="HealthRegenEnabled">
/// Регенерация в бою выключена в v1.0 (T-05, §7.5); поле фиксирует это в журнале явно, а не
/// подразумевает. Значение всегда `false`, пока владелец не изменит правило.
/// </param>
public sealed record CombatResult(
    CombatOutcome Outcome,
    decimal DurationSeconds,
    decimal AttackerDamage,
    decimal DefenderDamage,
    IReadOnlyList<CombatFinalState> FinalStates,
    IReadOnlyList<CombatEvent> Events,
    ulong Seed,
    bool HealthRegenEnabled)
{
    /// <summary>Снятое HP указанной стороны (§7.3).</summary>
    public decimal DamageOf(CombatSide side) => side switch
    {
        CombatSide.Attacker => AttackerDamage,
        CombatSide.Defender => DefenderDamage,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    /// <summary>Итоговое состояние бойца указанной стороны и позиции.</summary>
    public CombatFinalState FinalStateOf(CombatSide side, int position, int wave = 1) =>
        FinalStates.Single(state => state.Side == side && state.Position == position && state.Wave == wave);
}
