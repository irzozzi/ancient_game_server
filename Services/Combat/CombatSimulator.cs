namespace AncientServer.Services.Combat;

/// <summary>
/// Симулятор боя одного отряда (задача C03; ai-memory/COMBAT-SPEC.md §4, §5, §7, §8).
/// Что делает этот модуль и что — нет:
/// <list type="bullet">
/// <item>входит: расписание ударов `t_k = k × 60/ASPD` с первым ударом `t = 0`, такты с
/// одновременным разрешением обеих сторон (§4.1–§4.2), выбор цели по §5, снятие только фактически
/// потерянного HP, смерти, условия завершения §7, предел шагов §4.7 и детерминизм §8;</item>
/// <item>не входит: реальные навыки (есть только явная dev-заглушка C04), регенерация/лечение в бою (T-05, Q2), щиты (T-06),
/// награды и вход в лагерь/подземелье (C05/C06), сетевой real-time слой.</item>
/// </list>
/// Характеристики берутся из снимка <see cref="CombatantStats"/> и в бою не пересчитываются
/// (§3.3): попадание и пересечение порога 10 % снимок не меняют.
/// </summary>
public static class CombatSimulator
{
    /// <summary>
    /// Таймер боя — 120 секунд модельного времени (§7.1). Бой закрывается интервалом `[0, 120)`:
    /// событие ровно на 120.000 с **не выполняется** (T-03), иначе при целочисленном `ASPD` удар
    /// `k = 2 × ASPD` менял бы победителя (пример E4).
    /// </summary>
    public const decimal MaxDurationSeconds = 120m;

    /// <summary>
    /// Предел событий боя (T-10, §4.7). Превышающий предел график отклоняется до запуска;
    /// ограничение безопасности никогда не определяет победителя. Вместе с монотонным ростом времени это исключает бесконечный бой.
    /// </summary>
    public const int MaxEvents = 100_000;

    /// <summary>
    /// Рассчитывает бой до исхода и возвращает результат с журналом.
    /// Одинаковые списки бойцов (любой порядок перечисления) и одинаковый seed дают идентичный
    /// результат: внутри боя нет времени сервера, обращений к БД и `System.Random` (§8.2).
    /// </summary>
    /// <param name="attackers">Бойцы стороны игрока (позиции 1–5, без дублей).</param>
    /// <param name="defenders">Бойцы противника (позиции 1–5, без дублей).</param>
    /// <param name="seed">64-битный seed боя; генерирует и сохраняет сервер (§8.3).</param>
    /// <param name="damageType">
    /// Тип урона обычной атаки. По T-07 (вопрос Q5 открыт) все классы бьют физически, но тип
    /// остаётся параметром, чтобы ответ владельца не потребовал второй математики.
    /// </param>
    public static CombatResult Run(
        IReadOnlyList<CombatFighter> attackers,
        IReadOnlyList<CombatFighter> defenders,
        ulong seed,
        DamageType damageType = DamageType.Physical,
        bool enableTestStrike = false,
        bool enableHealthRegen = false,
        bool enableSkills = false)
    {
        ValidateLineup(attackers, CombatSide.Attacker, nameof(attackers));
        ValidateLineup(defenders, CombatSide.Defender, nameof(defenders));
        if (!Enum.IsDefined(damageType)) throw new ArgumentOutOfRangeException(nameof(damageType));

        // Reject an excessive schedule before execution; never turn a safety limit into a win.
        decimal budget = 0;
        foreach (var f in attackers.Concat(defenders))
        {
            if (f.Stats.AttackSpeed > MaxEvents) throw new ArgumentOutOfRangeException(nameof(attackers), "Combat schedule exceeds event budget.");
            budget += f.AttacksAtAll ? decimal.Ceiling(f.Stats.AttackSpeed * 2m) + (enableTestStrike ? 1 : 0) : 0;
        }
        if (budget > MaxEvents) throw new ArgumentOutOfRangeException(nameof(attackers), "Combat schedule exceeds event budget.");
        var activated = new HashSet<CombatFighter>();
        var slots = new List<Slot>(attackers.Count + defenders.Count);
        foreach (var fighter in attackers) slots.Add(new Slot(fighter));
        foreach (var fighter in defenders) slots.Add(new Slot(fighter));

        slots.Sort(CompareScheduleOrder);
        var slotOf = new Dictionary<CombatFighter, Slot>(slots.Count);
        foreach (var slot in slots) slotOf[slot.Fighter] = slot;

        var fighters = new CombatFighter[slots.Count];
        for (int i = 0; i < slots.Count; i++) fighters[i] = slots[i].Fighter;

        var random = new CombatRandom(seed);
        var events = new List<CombatEvent>();
        var damage = new decimal[3];
        decimal nextRegen = 1m;

        while (true)
        {
            // Момент следующего такта — минимум по живым бойцам, у которых есть удары.
            decimal? nextTime = null;
            foreach (var slot in slots)
            {
                if (slot.Health <= 0m || !slot.Fighter.AttacksAtAll) continue;
                decimal time = slot.NextAttackTime;
                if (nextTime is null || time < nextTime) nextTime = time;
            }

            if ((enableHealthRegen || enableSkills) && nextRegen < MaxDurationSeconds && (nextTime is null || nextRegen < nextTime))
                nextTime = nextRegen;

            // Событий нет вообще (все ASPD = 0) либо следующий такт вне интервала `[0, 120)`:
            // бой закрывается по таймеру (§4.4, §4.5, E8.1).
            if (nextTime is null || nextTime.Value >= MaxDurationSeconds)
                return Build(FromDamage(damage), MaxDurationSeconds, slots, events, seed, damage, enableHealthRegen);

            decimal now = nextTime.Value;

            // Снапшот такта: состав атакующих фиксируется до применения урона (§4.2, шаги 1–2).
            var due = new List<Slot>(slots.Count);
            foreach (var slot in slots)
            {
                if (slot.Health <= 0m || !slot.Fighter.AttacksAtAll) continue;
                if (slot.NextAttackTime == now) due.Add(slot);
            }
            due.Sort(CompareScheduleOrder);

            int tickEventStart = events.Count;
            Cycle(now, due, fighters, slotOf, damageType, random, damage, events);

            // The dev effect is a separate simultaneous phase after normal hits. No dead actor,
            // no post-battle damage, no recursion. Each fighter can activate at most once.
            if (enableTestStrike && slots.Any(s => s.Fighter.Side == CombatSide.Attacker && s.Health > 0)
                && slots.Any(s => s.Fighter.Side == CombatSide.Defender && s.Health > 0))
            {
                var skillDue = due.Where(s => s.Health > 0 && activated.Add(s.Fighter)).ToList();
                Cycle(now, skillDue, fighters, slotOf, damageType, random, damage, events, "dev.test-strike.v1");
            }

            // Provisional regeneration: once per simulated second after damage. Dead fighters
            // never resurrect. Healing is explicitly journalled and never counted as damage.
            if ((enableHealthRegen || enableSkills) && now == nextRegen)
            {
                foreach (var slot in slots.Where(x => x.Health > 0m))
                {
                    if (enableSkills) slot.Energy = Math.Min(100m, slot.Energy + slot.Fighter.Stats.EnergyRegen);
                    decimal heal = enableHealthRegen ? Math.Min(slot.Fighter.Stats.HealthRegen, slot.Fighter.Stats.MaxHealth - slot.Health) : 0m;
                    if (heal <= 0m) continue;
                    slot.Health += heal;
                    var f = slot.Fighter;
                    events.Add(new CombatEvent(now, f.Side, f.Position, f.FighterId, f.Side, f.Position,
                        f.FighterId, false, false, 0m, 0m, "provisional.hp-regeneration.v1", heal));
                }
                nextRegen++;
            }

            if (enableSkills)
            {
                // Energy is server-owned and battle-local: successful normal hits and received
                // damage grant energy, capped at 100. The provisional active skill costs 100.
                foreach (var entry in events.Skip(tickEventStart).Where(e => e.EffectId is null && !e.Dodged))
                {
                    var actor = slots.Single(x => x.Fighter.Side == entry.Side && x.Fighter.FighterId == entry.FighterId);
                    actor.Energy = Math.Min(100m, actor.Energy + actor.Fighter.Stats.EnergyPerHit);
                    if (entry.AppliedDamage > 0)
                    {
                        var victim = slots.Single(x => x.Fighter.Side == entry.TargetSide && x.Fighter.FighterId == entry.TargetFighterId);
                        victim.Energy = Math.Min(100m, victim.Energy + victim.Fighter.Stats.EnergyPerDamage);
                    }
                }
                var skillDue = slots.Where(s => s.Health > 0m && s.Energy >= 100m).ToList();
                foreach (var slot in skillDue) slot.Energy -= 100m;
                Cycle(now, skillDue, fighters, slotOf, damageType, random, damage, events, "provisional.power-strike.v1", CompletionBalance.Data.SkillDamageMultiplier);
            }

            // Смерти фиксируются после применения всех ударов такта (§4.2, шаг 6).
            bool attackerAlive = false, defenderAlive = false;
            foreach (var slot in slots)
            {
                if (slot.Health <= 0m) continue;
                if (slot.Fighter.Side == CombatSide.Attacker) attackerAlive = true;
                else defenderAlive = true;
            }

            if (!attackerAlive || !defenderAlive)
            {
                var outcome = (attackerAlive, defenderAlive) switch
                {
                    (false, false) => CombatOutcome.BothLose, // одновременная гибель (§7.2)
                    (true, false) => CombatOutcome.AttackerWin,
                    _ => CombatOutcome.DefenderWin,
                };
                return Build(outcome, now, slots, events, seed, damage, enableHealthRegen);
            }

            // Предел шагов (T-10): защита от бесконечного боя на «нулевом» уроне.
            if (events.Count > MaxEvents)
                throw new InvalidOperationException("Combat event budget exceeded.");
        }
    }

    /// <summary>
    /// Один такт (§4.2): все удары такта разрешаются по снапшоту, затем применяются пакетом по
    /// каждой цели. Следствия, зафиксированные спецификацией: боец, убитый в этом такте, всё равно
    /// наносит свой удар; боец, мёртвый на снапшоте, ударов не наносит; двойного счёта «последних
    /// HP» нет, потому что снятое HP по цели за такт не превышает её HP.
    /// </summary>
    private static void Cycle(
        decimal now,
        List<Slot> due,
        CombatFighter[] fighters,
        Dictionary<CombatFighter, Slot> slotOf,
        DamageType damageType,
        CombatRandom random,
        decimal[] damage,
        List<CombatEvent> events,
        string? effectId = null, decimal skillMultiplier = 1m)
    {
        var hits = new List<Hit>(due.Count);
        foreach (var attacker in due)
        {
            var target = CombatTargeting.Select(
                fighters,
                CombatFormation.Opposite(attacker.Fighter.Side),
                fighter => slotOf[fighter].Health);
            if (target is null) continue; // нет живой цели — удар пропадает (§5.2)

            var resolved = CombatDamage.Resolve(
                attacker.Fighter.Stats,
                slotOf[target].Fighter.Stats,
                attacker.Fighter.DamageType ?? damageType,
                random);
            hits.Add(new Hit(attacker, slotOf[target], resolved with { Damage = resolved.Damage * skillMultiplier }));
        }

        if (effectId is null) foreach (var attacker in due) attacker.Advance();

        // Сырой урон по одной цели складывается и один раз ограничивается её HP на снапшоте:
        // избыточный урон в счёт не идёт (§4.2, §7.3). Порядок ударов на сумму не влияет (T-01).
        var taken = new Dictionary<CombatFighter, decimal>();
        foreach (var hit in hits)
        {
            decimal raw = hit.Result.Dodged ? 0m : hit.Result.Damage;
            taken.TryGetValue(hit.Target.Fighter, out decimal sum);
            taken[hit.Target.Fighter] = sum + raw;
        }

        var remaining = new Dictionary<CombatFighter, decimal>(taken.Count);
        foreach (var (targetId, sum) in taken)
        {
            var slot = slotOf[targetId];
            decimal applied = Math.Min(sum, slot.Health);
            slot.Health -= applied;
            remaining[targetId] = applied;
            // Снятое HP цели засчитывается атакующей стороне (§7.3, примеры E3–E6).
            damage[(int)CombatFormation.Opposite(slot.Fighter.Side)] += applied;
        }

        // Журнал в порядке (сторона, позиция, fighterId): снятое HP цели разбивается по её ударам
        // без изменения суммы и исхода. Порядок вывода на результат не влияет (§4.2).
        foreach (var hit in hits)
        {
            decimal raw = hit.Result.Dodged ? 0m : hit.Result.Damage;
            decimal left = remaining[hit.Target.Fighter];
            decimal applied = Math.Min(left, raw);
            remaining[hit.Target.Fighter] = left - applied;

            events.Add(new CombatEvent(
                now,
                hit.Attacker.Fighter.Side,
                hit.Attacker.Fighter.Position,
                hit.Attacker.Fighter.FighterId,
                hit.Target.Fighter.Side,
                hit.Target.Fighter.Position,
                hit.Target.Fighter.FighterId,
                hit.Result.Dodged,
                hit.Result.Critical,
                raw,
                applied, effectId));
        }
    }

    /// <summary>
    /// Порядок обхода событий такта (§8.2): сторона, затем позиция, затем `fighterId` (ordinal).
    /// Фиксирует порядок обращений к генератору и журнал, поэтому стабилен между повторами.
    /// </summary>
    private static int CompareScheduleOrder(Slot left, Slot right)
    {
        int bySide = ((int)left.Fighter.Side).CompareTo((int)right.Fighter.Side);
        if (bySide != 0) return bySide;

        int byPosition = left.Fighter.Position.CompareTo(right.Fighter.Position);
        if (byPosition != 0) return byPosition;

        return string.CompareOrdinal(left.Fighter.FighterId, right.Fighter.FighterId);
    }

    /// <summary>
    /// Исход по таймеру (§7.1): побеждает сторона с большим фактически снятым HP; при равенстве —
    /// ничья, включая `0 = 0`. Одновременная гибель сюда не попадает: она определяется раньше (§7.2).
    /// </summary>
    private static CombatOutcome FromDamage(decimal[] damage)
    {
        decimal attacker = damage[(int)CombatSide.Attacker];
        decimal defender = damage[(int)CombatSide.Defender];
        if (attacker > defender) return CombatOutcome.AttackerWin;
        if (defender > attacker) return CombatOutcome.DefenderWin;
        return CombatOutcome.Draw;
    }

    /// <summary>
    /// Собирает результат боя: итоговое HP бойцов и снятый урон. Снятый урон стороны равен сумме
    /// потерь HP противоположной стороны, то есть не включает избыточный урон (§7.3).
    /// </summary>
    private static CombatResult Build(
        CombatOutcome outcome,
        decimal durationSeconds,
        List<Slot> slots,
        List<CombatEvent> events,
        ulong seed, decimal[] damage, bool regenEnabled)
    {
        var finalStates = new CombatFinalState[slots.Count];
        decimal attackerDamage = damage[(int)CombatSide.Attacker], defenderDamage = damage[(int)CombatSide.Defender];

        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            finalStates[i] = new CombatFinalState(
                slot.Fighter.Side,
                slot.Fighter.Position,
                slot.Fighter.FighterId,
                slot.Health);

            // Damage totals include repeated damage after healing; net HP loss is not damage.
        }

        return new CombatResult(
            outcome,
            durationSeconds,
            attackerDamage,
            defenderDamage,
            finalStates,
            events,
            seed,
            HealthRegenEnabled: regenEnabled);
    }

    /// <summary>
    /// Проверки входного состава (§4.6): сторона не пуста, бойцы принадлежат именно ей, позиции 1–5
    /// не повторяются. Боец с HP = 0 отклоняется ещё в <see cref="CombatFighter"/>.
    /// </summary>
    private static void ValidateLineup(
        IReadOnlyList<CombatFighter> lineup,
        CombatSide expectedSide,
        string paramName)
    {
        ArgumentNullException.ThrowIfNull(lineup, paramName);
        if (lineup.Count == 0)
            throw new ArgumentException("Сторона без бойцов не вступает в бой (COMBAT-SPEC §4.6).", paramName);

        var positions = new HashSet<int>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (lineup.Count > 5) throw new ArgumentException("Squad exceeds five fighters.", paramName);
        foreach (var fighter in lineup)
        {
            ArgumentNullException.ThrowIfNull(fighter, paramName);
            if (fighter.Side != expectedSide)
                throw new ArgumentException(
                    $"Боец позиции {fighter.Position} передан не на свою сторону.", paramName);
            if (!ids.Add(fighter.FighterId)) throw new ArgumentException("Duplicate fighter identity.", paramName);
            if (!positions.Add(fighter.Position))
                throw new ArgumentException($"Позиция {fighter.Position} занята дважды.", paramName);
        }
    }

    /// <summary>Изменяемое состояние бойца в бою: текущее HP и номер следующего удара.</summary>
    private sealed class Slot
    {
        private long _attackIndex;

        public Slot(CombatFighter fighter)
        {
            Fighter = fighter;
            Health = fighter.Stats.CurrentHealth;
        }

        public CombatFighter Fighter { get; }

        /// <summary>Текущее HP; меняется только симулятором и только внутри такта.</summary>
        public decimal Health { get; set; }

        public decimal Energy { get; set; }

        /// <summary>`t_k = k × interval` умножением, без накопления суммы (§4.1).</summary>
        public decimal NextAttackTime => _attackIndex == 0 ? 0m
            : Fighter.Stats.AttackSpeed < 0.5m ? MaxDurationSeconds
            : _attackIndex * 60m / Fighter.Stats.AttackSpeed;

        /// <summary>Следующий удар бойца — на следующем шаге его расписания.</summary>
        public void Advance() => _attackIndex++;
    }

    private readonly record struct Hit(Slot Attacker, Slot Target, CombatAttackResult Result);
}
