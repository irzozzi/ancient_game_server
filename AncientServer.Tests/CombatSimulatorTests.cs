using System.Globalization;
using AncientServer.Services;
using AncientServer.Services.Combat;

namespace AncientServer.Tests;

/// <summary>
/// Цикл боя одного отряда (задача C03; ai-memory/COMBAT-SPEC.md §4, §7, §8): такты с
/// одновременным разрешением обеих сторон, снятие только фактически потерянного HP, условия
/// завершения (выбывание стороны, таймер 120 с без события ровно на 120, ничья при равном уроне,
/// одновременная гибель «оба проиграли»), предел шагов и воспроизводимость по seed.
///
/// Числа взяты из примеров E3–E6 спецификации (учебные входы с простыми числами), а не из
/// «похожей игры». Все сценарии без уклонений и критов, поэтому результат не зависит от seed —
/// проверяется механика, а не баланс.
/// </summary>
public sealed class CombatSimulatorTests
{
    private const ulong Seed = 20261101UL;

    /// <summary>Боец с явными числами; id выводится из стороны и позиции для читаемого журнала.</summary>
    private static CombatFighter Fighter(
        CombatSide side,
        int position,
        decimal attack,
        decimal attackSpeed,
        decimal maxHealth = 1000m,
        decimal? currentHealth = null,
        decimal armor = 0m,
        decimal dodge = 0m,
        decimal critChance = 0m)
        => new(
            side,
            position,
            $"{(side == CombatSide.Attacker ? "A" : "B")}{position}",
            new CombatantStats(
                attack: attack,
                attackSpeed: attackSpeed,
                armor: armor,
                magicResist: 0m,
                dodge: dodge,
                critChance: critChance,
                maxHealth: maxHealth,
                currentHealth: currentHealth ?? maxHealth));

    // ---------- E3. Ряды, минимальное HP цели и отсутствие overkill ----------

    [Fact]
    public void E3_TargetSelectionByRow_AndOnlyActuallyRemovedHealthCounts()
    {
        var a1 = Fighter(CombatSide.Attacker, 1, attack: 60m, attackSpeed: 60m);
        var a2 = Fighter(CombatSide.Attacker, 4, attack: 40m, attackSpeed: 30m);
        var b1 = Fighter(CombatSide.Defender, 1, attack: 0m, attackSpeed: 0m, maxHealth: 30m);
        var b2 = Fighter(CombatSide.Defender, 2, attack: 0m, attackSpeed: 0m, maxHealth: 100m);
        var b3 = Fighter(CombatSide.Defender, 4, attack: 0m, attackSpeed: 0m, maxHealth: 500m);

        var result = CombatSimulator.Run(new[] { a1, a2 }, new[] { b1, b2, b3 }, Seed);

        Assert.Equal(CombatOutcome.AttackerWin, result.Outcome);
        Assert.Equal(9m, result.DurationSeconds); // B3 добит на t = 9
        Assert.Equal(630m, result.AttackerDamage); // 30 + 100 + 500 — избыточный урон не в счёт
        Assert.Equal(0m, result.DefenderDamage);
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Defender, 1).Health);
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Defender, 2).Health);
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Defender, 4).Health);

        var firstCycle = result.Events.Where(e => e.TimeSeconds == 0m).ToList();
        Assert.Equal(2, firstCycle.Count); // A1 и A2 бьют в одном такте
        Assert.All(firstCycle, e => Assert.Equal(1, e.TargetPosition)); // B1 — минимум переднего ряда
        Assert.Equal(100m, firstCycle.Sum(e => e.RawDamage));
        Assert.Equal(30m, firstCycle.Sum(e => e.AppliedDamage)); // избыточные 70 не учитываются

        // Второй такт: B1 мёртв, цель — B2 (передний ряд, наименьшее HP), а не B3 из заднего ряда.
        var secondCycle = result.Events.Where(e => e.TimeSeconds == 1m).ToList();
        Assert.Single(secondCycle); // A2 бьёт раз в 2 секунды
        Assert.Equal(2, secondCycle[0].TargetPosition);

        var killingBlow = Assert.Single(result.Events, e => e.TimeSeconds == 9m);
        Assert.Equal(60m, killingBlow.RawDamage);
        Assert.Equal(20m, killingBlow.AppliedDamage); // остаток HP B3 перед ударом
        Assert.Equal(4, killingBlow.TargetPosition); // задний ряд выбирается после переднего
        Assert.Equal(CombatRow.Back, CombatFormation.RowOf(killingBlow.TargetPosition));
    }

    // ---------- E4. Граница 120 секунд (T-03) ----------

    [Fact]
    public void E4_EventAtExactly120Seconds_IsNotExecuted()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 10m, attackSpeed: 6m, maxHealth: 90m);
        var b = Fighter(CombatSide.Defender, 1, attack: 10m, attackSpeed: 4m, maxHealth: 1000m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        // По T-03 бой закрывается интервалом [0, 120): 120 > 80 — победа стороны игрока.
        Assert.Equal(CombatOutcome.AttackerWin, result.Outcome);
        Assert.Equal(CombatSimulator.MaxDurationSeconds, result.DurationSeconds);
        Assert.Equal(120m, result.AttackerDamage); // 12 ударов
        Assert.Equal(80m, result.DefenderDamage); // 8 ударов
        Assert.Equal(10m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
        Assert.Equal(880m, result.FinalStateOf(CombatSide.Defender, 1).Health);
        Assert.All(result.Events, e => Assert.True(e.TimeSeconds < CombatSimulator.MaxDurationSeconds));
        Assert.Equal(20, result.Events.Count);
    }

    // ---------- E5. Равный урон на таймере — ничья ----------

    [Fact]
    public void E5_EqualRemovedHealthOnTimer_IsDraw()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 30m, attackSpeed: 6m);
        var b = Fighter(CombatSide.Defender, 1, attack: 36m, attackSpeed: 5m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.Draw, result.Outcome);
        Assert.Equal(CombatSimulator.MaxDurationSeconds, result.DurationSeconds);
        Assert.Equal(360m, result.AttackerDamage);
        Assert.Equal(360m, result.DefenderDamage);
        Assert.Equal(640m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
        Assert.Equal(640m, result.FinalStateOf(CombatSide.Defender, 1).Health);
    }

    // ---------- E6. Одновременная гибель — «оба проиграли» ----------

    [Fact]
    public void E6_SimultaneousDeath_IsBothLose_NotDraw()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 60m, attackSpeed: 60m, maxHealth: 50m);
        var b = Fighter(CombatSide.Defender, 1, attack: 70m, attackSpeed: 60m, maxHealth: 50m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.BothLose, result.Outcome);
        Assert.Equal(0m, result.DurationSeconds);
        Assert.Equal(50m, result.AttackerDamage); // избыточные 10 не считаются
        Assert.Equal(50m, result.DefenderDamage); // избыточные 20 не считаются
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Defender, 1).Health);
        Assert.Equal(2, result.Events.Count); // оба удара такта t = 0
    }

    [Fact]
    public void FighterKilledInThisCycle_StillStrikes_AndNeverStrikesAgain()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 5m, attackSpeed: 60m, maxHealth: 10m);
        var b = Fighter(CombatSide.Defender, 1, attack: 100m, attackSpeed: 60m, maxHealth: 1000m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.DefenderWin, result.Outcome);
        Assert.Equal(0m, result.DurationSeconds);
        Assert.Equal(2, result.Events.Count); // на снапшоте такта A1 был жив и ударил
        Assert.Equal(5m, result.AttackerDamage);
        Assert.Equal(10m, result.DefenderDamage); // снято ровно 10 HP, избыточные 90 не в счёт
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
        Assert.Single(result.Events, e => e.Side == CombatSide.Attacker);
    }

    // ---------- Overkill и снимок характеристик ----------

    [Fact]
    public void Overkill_IsNotCountedInDamage_ButRawDamageIsKeptInJournal()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 100m, attackSpeed: 60m);
        var b = Fighter(CombatSide.Defender, 1, attack: 0m, attackSpeed: 0m, maxHealth: 30m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.AttackerWin, result.Outcome);
        Assert.Equal(30m, result.AttackerDamage);
        var onlyEvent = Assert.Single(result.Events);
        Assert.Equal(100m, onlyEvent.RawDamage);
        Assert.Equal(30m, onlyEvent.AppliedDamage);
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Defender, 1).Health);
    }

    [Fact]
    public void HealthBelowTenPercentInsideBattle_DoesNotRemoveFighter_AndSnapshotIsNotRecalculated()
    {
        // Боец начинает с 100 из 100 HP; после первого такта у него 10 HP (10 %), но выбывает он
        // только при HP = 0 (COMBAT-SPEC §3.3). Если бы снимок пересчитывался по текущему HP,
        // второй удар был бы слабее и реже.
        var a = Fighter(CombatSide.Attacker, 1, attack: 10m, attackSpeed: 60m, maxHealth: 100m);
        var b = Fighter(CombatSide.Defender, 1, attack: 90m, attackSpeed: 60m, maxHealth: 1000m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.DefenderWin, result.Outcome);
        var attacks = result.Events.Where(e => e.Side == CombatSide.Attacker).ToList();
        Assert.Equal(2, attacks.Count); // t = 0 и t = 1
        Assert.All(attacks, e => Assert.Equal(10m, e.RawDamage)); // атака не ослаблена
        Assert.Equal(1m, attacks[1].TimeSeconds - attacks[0].TimeSeconds); // интервал не вырос
        Assert.Equal(0m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
        Assert.Equal(980m, result.FinalStateOf(CombatSide.Defender, 1).Health); // 1000 − 10 − 10
    }

    // ---------- Предел шагов и отсутствие бесконечного боя ----------

    [Fact]
    public void AttackSpeedZero_ProducesNoEvents_AndClosesAsDrawAtTimer()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 50m, attackSpeed: 0m);
        var b = Fighter(CombatSide.Defender, 1, attack: 50m, attackSpeed: 0m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.Draw, result.Outcome); // 0 = 0 (§7.1, E8.1)
        Assert.Equal(CombatSimulator.MaxDurationSeconds, result.DurationSeconds);
        Assert.Empty(result.Events);
        Assert.Equal(0m, result.AttackerDamage);
        Assert.Equal(0m, result.DefenderDamage);
        Assert.Equal(1000m, result.FinalStateOf(CombatSide.Attacker, 1).Health);
    }

    [Fact]
    public void ZeroDamage_EndsByTimerInsteadOfLoopingForever()
    {
        var a = Fighter(CombatSide.Attacker, 1, attack: 0m, attackSpeed: 60m);
        var b = Fighter(CombatSide.Defender, 1, attack: 0m, attackSpeed: 60m);

        var result = CombatSimulator.Run(new[] { a }, new[] { b }, Seed);

        Assert.Equal(CombatOutcome.Draw, result.Outcome);
        Assert.Equal(CombatSimulator.MaxDurationSeconds, result.DurationSeconds);
        Assert.Equal(240, result.Events.Count); // 120 тактов × 2 нулевых удара, t = 0…119
        Assert.All(result.Events, e => Assert.True(e.RawDamage == 0m && e.AppliedDamage == 0m));
    }

    [Fact]
    public void EventLimit_RejectsProfileInsteadOfAwardingTruncatedBattle()
    {
        // Очень высокая скорость атаки: интервал 60/1 000 000 = 0.00006 с, событий до 120 с было бы
        // больше двух миллионов. Срабатывает предел T-10, бой закрывается по правилам таймера.
        var a = Fighter(CombatSide.Attacker, 1, attack: 0m, attackSpeed: 1_000_000m);
        var b = Fighter(CombatSide.Defender, 1, attack: 0m, attackSpeed: 1_000_000m);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CombatSimulator.Run(new[] { a }, new[] { b }, Seed));
    }

    // ---------- Воспроизводимость (§8) ----------

    [Fact]
    public void SameSeedAndState_GiveIdenticalJournal_RegardlessOfInputOrder()
    {
        var a1 = Fighter(CombatSide.Attacker, 1, attack: 40m, attackSpeed: 69m,
            maxHealth: 207m, currentHealth: 150m, dodge: 0.05m, critChance: 0.10m);
        var a2 = Fighter(CombatSide.Attacker, 2, attack: 30m, attackSpeed: 55m,
            maxHealth: 152m, dodge: 0.02m, critChance: 0.05m);
        var b1 = Fighter(CombatSide.Defender, 1, attack: 35m, attackSpeed: 60m,
            maxHealth: 300m, armor: 5m, dodge: 0.03m, critChance: 0.07m);
        var b2 = Fighter(CombatSide.Defender, 4, attack: 25m, attackSpeed: 45m,
            maxHealth: 200m, armor: 2m);

        var first = CombatSimulator.Run(new[] { a1, a2 }, new[] { b1, b2 }, Seed);
        var second = CombatSimulator.Run(new[] { a2, a1 }, new[] { b2, b1 }, Seed);

        Assert.Equal(Describe(first), Describe(second));
        Assert.Equal(Seed, first.Seed);
        Assert.False(first.HealthRegenEnabled); // T-05: регенерация в бою выключена

        // Снимок бойца — не изменяемое состояние боя: повторный прогон не зависит от первого.
        Assert.Equal(150m, a1.Stats.CurrentHealth);
        Assert.Equal(207m, a1.Stats.MaxHealth);
    }

    // ---------- Вход в бой (§3.3, §4.6) ----------

    [Fact]
    public void HeroAtExactlyTenPercent_IsRefusedEntry_AboveTenPercentIsAdmitted()
    {
        var warrior = HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Green, 1, 1);
        Assert.Equal(207m, warrior.Health); // книга характеристик, COMBAT-SPEC §9/E7

        decimal tenPercent = warrior.Health / 10m; // 20.7 из 207 — ровно 10 %
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatFighter.FromHero(
            CombatSide.Attacker, 1, "hero-1", warrior, tenPercent));

        var admitted = CombatFighter.FromHero(
            CombatSide.Attacker, 1, "hero-1", warrior, tenPercent + 0.01m);

        Assert.True(admitted.Stats.CurrentHealth > tenPercent);
        Assert.Equal(
            warrior.Attack * (admitted.Stats.CurrentHealth / warrior.Health),
            admitted.Stats.Attack);
        Assert.Equal(CombatRow.Front, admitted.Row); // позиция 1 — передний ряд (3+2)
    }

    [Fact]
    public void DegenerateLineups_AreRefused()
    {
        var attacker = Fighter(CombatSide.Attacker, 1, attack: 10m, attackSpeed: 60m);
        var defender = Fighter(CombatSide.Defender, 1, attack: 10m, attackSpeed: 60m);

        // Пустая сторона — отказ во входе, а не «бой вхолостую» (§4.6).
        Assert.Throws<ArgumentException>(() =>
            CombatSimulator.Run(Array.Empty<CombatFighter>(), new[] { defender }, Seed));

        // Боец передан не на свою сторону.
        Assert.Throws<ArgumentException>(() =>
            CombatSimulator.Run(new[] { defender }, new[] { defender }, Seed));

        // Одна позиция занята дважды.
        Assert.Throws<ArgumentException>(() =>
            CombatSimulator.Run(new[] { attacker, attacker }, new[] { defender }, Seed));

        // Боец с HP = 0 не вступает в бой.
        var dead = new CombatantStats(
            attack: 1m, attackSpeed: 60m, armor: 0m, magicResist: 0m,
            dodge: 0m, critChance: 0m, maxHealth: 100m, currentHealth: 0m);
        Assert.Throws<ArgumentException>(() =>
            new CombatFighter(CombatSide.Attacker, 2, "dead", dead));
    }

    /// <summary>Полное текстовое представление результата для сравнения двух прогонов.</summary>
    private static string Describe(CombatResult result) => string.Join("|",
        result.Outcome.ToString(),
        result.DurationSeconds.ToString(CultureInfo.InvariantCulture),
        result.AttackerDamage.ToString(CultureInfo.InvariantCulture),
        result.DefenderDamage.ToString(CultureInfo.InvariantCulture),
        string.Join(";", result.FinalStates.Select(
            state => $"{state.Side}{state.Position}={state.Health}")),
        string.Join(";", result.Events.Select(evt =>
            $"{evt.TimeSeconds}/{evt.Side}{evt.Position}>{evt.TargetSide}{evt.TargetPosition}" +
            $"/{evt.Dodged}/{evt.Critical}/{evt.RawDamage}/{evt.AppliedDamage}")));
}
