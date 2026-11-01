using AncientServer.Services;
using AncientServer.Services.Combat;

namespace AncientServer.Tests;

/// <summary>
/// Обычная атака без навыков (задача C02): формула владельца 01.11.2026
/// `Attack × 100 / (100 + Defense)`, фиксированный крит ×1.5, порядок «уклонение → крит → защита»
/// и границы из ai-memory/COMBAT-SPEC.md §6/§9 (E1, E2, E8).
///
/// Числа берутся из решений владельца и книги характеристик (через `HeroStatsCalculator`),
/// а не из «похожей игры». Сравнение дробей идёт либо теми же операциями `decimal`, либо с
/// явным округлением до 4 знаков — промежуточного округления в расчёте нет (T-04).
/// Тесты работают только с числами: ни БД, ни контроллеров.
/// </summary>
public sealed class CombatDamageTests
{
    private const ulong Seed = 42UL;

    private static HeroStats WarriorGreen => HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Green, 1, 1);
    private static HeroStats HunterGreen => HeroStatsCalculator.Calculate(HeroClass.Hunter, HeroRarity.Green, 1, 1);

    private static CombatantStats Fighter(
        decimal attack = 0m,
        decimal armor = 0m,
        decimal magicResist = 0m,
        decimal dodge = 0m,
        decimal critChance = 0m,
        decimal attackSpeed = 60m,
        decimal maxHealth = 1000m,
        decimal? currentHealth = null)
        => new(
            attack: attack,
            attackSpeed: attackSpeed,
            armor: armor,
            magicResist: magicResist,
            dodge: dodge,
            critChance: critChance,
            maxHealth: maxHealth,
            currentHealth: currentHealth ?? maxHealth);

    // ---------- E1. Числа владельца: 50 атаки, 50 брони ----------

    [Fact]
    public void E1_NormalHit_UsesSmoothDefenseFormula()
    {
        var attacker = Fighter(attack: 50m);
        var defender = Fighter(armor: 50m, maxHealth: 1000m);
        var random = new CombatRandom(Seed);

        var result = CombatDamage.Resolve(attacker, defender, DamageType.Physical, random);

        Assert.True(result.Hit);
        Assert.False(result.Critical);
        Assert.Equal(5000m / 150m, result.Damage); // 33.3333… без округления в цепочке
        Assert.Equal(33.3333m, decimal.Round(result.Damage, 4));
    }

    [Fact]
    public void E1_CriticalHit_MultipliesCalculatedDamageByFixedOneAndHalf()
    {
        var attacker = Fighter(attack: 50m, critChance: 1m); // шанс 1 — крит гарантирован
        var defender = Fighter(armor: 50m);
        var random = new CombatRandom(Seed);

        var result = CombatDamage.Resolve(attacker, defender, DamageType.Physical, random);

        Assert.True(result.Hit);
        Assert.True(result.Critical);
        Assert.Equal(5000m / 150m * 1.5m, result.Damage);
        Assert.Equal(50.0000m, decimal.Round(result.Damage, 4));

        // Крит не подменяется на `1 + CritDamage` (= 1.63 у воителя green L1).
        Assert.Equal(1.5m, CombatDamage.CriticalMultiplier);
        Assert.NotEqual(5000m / 150m * (1m + WarriorGreen.CritDamage), result.Damage);
    }

    // ---------- E2. Снимок героя: ослабление по стартовому HP и защита цели ----------

    [Fact]
    public void E2_WarriorAtHalfHealth_ScalesCombatStatsFromHealthRatio()
    {
        var stats = CombatantStats.FromHero(WarriorGreen, currentHp: 103.5m);

        Assert.Equal(14m, stats.Attack);          // 28 × 0.5
        Assert.Equal(34.5m, stats.AttackSpeed);   // 69 × 0.5 — частота, не сила удара
        Assert.Equal(6m, stats.Armor);            // 12 × 0.5
        Assert.Equal(3m, stats.MagicResist);      // 6 × 0.5
        Assert.Equal(0.015m, stats.Dodge);        // 0.03 × 0.5
        Assert.Equal(0.034m, stats.CritChance);   // 0.068 × 0.5
        Assert.Equal(207m, stats.MaxHealth);      // максимальное HP не масштабируется
        Assert.Equal(103.5m, stats.CurrentHealth);
        Assert.True(stats.IsAlive);
    }

    [Fact]
    public void E2_HitsUseTargetArmor_FromRealProfiles()
    {
        var warrior = CombatantStats.FromHero(WarriorGreen, currentHp: 103.5m);
        var hunter = CombatantStats.FromHero(HunterGreen, currentHp: 152m);

        // Шансы цели обнулены, чтобы проверять только формулу; атака и защита — из профилей.
        var onHunter = CombatDamage.Resolve(
            Fighter(attack: warrior.Attack),
            Fighter(armor: hunter.Armor),
            DamageType.Physical,
            new CombatRandom(Seed));
        var onWarrior = CombatDamage.Resolve(
            Fighter(attack: hunter.Attack),
            Fighter(armor: warrior.Armor),
            DamageType.Physical,
            new CombatRandom(Seed));

        Assert.Equal(1400m / 105m, onHunter.Damage);    // 14 × 100 / (100 + 5)
        Assert.Equal(13.3333m, decimal.Round(onHunter.Damage, 4));
        Assert.Equal(3000m / 106m, onWarrior.Damage);   // 30 × 100 / (100 + 6)
        // COMBAT-SPEC §9/E2 показывает усечение «28.3018…»; округление до 4 знаков даёт 28.3019.
        // В расчёте промежуточного округления нет, поэтому сверяется выражение выше.
        Assert.Equal(28.3019m, decimal.Round(onWarrior.Damage, 4));
    }

    [Fact]
    public void E2_CriticalHits_MatchSpecVectors()
    {
        var warrior = CombatantStats.FromHero(WarriorGreen, currentHp: 103.5m);
        var hunter = CombatantStats.FromHero(HunterGreen, currentHp: 152m);

        var onHunter = CombatDamage.Resolve(
            Fighter(attack: warrior.Attack, critChance: 1m),
            Fighter(armor: hunter.Armor),
            DamageType.Physical,
            new CombatRandom(Seed));
        var onWarrior = CombatDamage.Resolve(
            Fighter(attack: hunter.Attack, critChance: 1m),
            Fighter(armor: warrior.Armor),
            DamageType.Physical,
            new CombatRandom(Seed));

        Assert.Equal(1400m / 105m * 1.5m, onHunter.Damage);
        Assert.Equal(20.0000m, decimal.Round(onHunter.Damage, 4));
        Assert.Equal(3000m / 106m * 1.5m, onWarrior.Damage);
        Assert.Equal(42.4528m, decimal.Round(onWarrior.Damage, 4));
    }

    [Fact]
    public void AttackSpeed_ChangesFrequencyOnly_NotSingleHitDamage()
    {
        var slow = Fighter(attack: 30m, attackSpeed: 30m);
        var fast = Fighter(attack: 30m, attackSpeed: 120m);
        var defender = Fighter(armor: 5m);

        var slowHit = CombatDamage.Resolve(slow, defender, DamageType.Physical, new CombatRandom(Seed));
        var fastHit = CombatDamage.Resolve(fast, defender, DamageType.Physical, new CombatRandom(Seed));

        Assert.Equal(3000m / 105m, slowHit.Damage);
        Assert.Equal(slowHit.Damage, fastHit.Damage); // скорость не множит силу одного удара
    }

    // ---------- Тип урона и защита ----------

    [Fact]
    public void DamageType_SelectsArmorOrMagicResist()
    {
        var attacker = Fighter(attack: 100m);
        var defender = Fighter(armor: 900m, magicResist: 0m);

        var physical = CombatDamage.Resolve(attacker, defender, DamageType.Physical, new CombatRandom(Seed));
        var magical = CombatDamage.Resolve(attacker, defender, DamageType.Magical, new CombatRandom(Seed));

        Assert.Equal(10000m / 1000m, physical.Damage);
        Assert.Equal(10m, physical.Damage);
        Assert.Equal(10000m / 100m, magical.Damage);
        Assert.Equal(100m, magical.Damage);
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatDamage.DefenseOf(defender, (DamageType)99));
    }

    [Fact]
    public void DefenseBoundaries_ZeroArmorGivesFullDamage_NegativeArmorIsRejected()
    {
        var attacker = Fighter(attack: 100m);

        var noArmor = CombatDamage.Resolve(attacker, Fighter(armor: 0m), DamageType.Physical, new CombatRandom(Seed));
        Assert.Equal(100m, noArmor.Damage); // E8.3: ARM = 0 — полный урон, не «минимум»

        var hugeArmor = CombatDamage.Resolve(attacker, Fighter(armor: 1_000_000m), DamageType.Physical, new CombatRandom(Seed));
        Assert.Equal(10000m / 1000100m, hugeArmor.Damage);
        Assert.True(hugeArmor.Damage > 0m); // урон не обнуляется и не «пробивает» защиту

        // E8.3: ARM = −20 дал бы 125 вместо снижения урона — это ошибка профиля (T-08).
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(attack: 100m, armor: -20m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatDamage.CalculateDamage(100m, -20m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatDamage.CalculateDamage(-1m, 0m));
    }

    [Fact]
    public void ZeroAttack_DealsZeroDamage_EvenWithGuaranteedCrit()
    {
        var attacker = Fighter(attack: 0m, critChance: 1m);
        var defender = Fighter(armor: 50m);

        var result = CombatDamage.Resolve(attacker, defender, DamageType.Physical, new CombatRandom(Seed));

        Assert.True(result.Hit);
        Assert.True(result.Critical);
        Assert.Equal(0m, result.Damage);
    }

    // ---------- Уклонение и точность ----------

    [Fact]
    public void DodgeAlways_MissesWithZeroDamage_AndDoesNotRollCrit()
    {
        var attacker = Fighter(attack: 100m, critChance: 1m);
        var defender = Fighter(dodge: 1m);
        var random = new CombatRandom(Seed);

        var miss = CombatDamage.Resolve(attacker, defender, DamageType.Physical, random);

        Assert.True(miss.Dodged);
        Assert.False(miss.Hit);
        Assert.False(miss.Critical);
        Assert.Equal(0m, miss.Damage);

        // Промах расходует только бросок уклонения; крит не бросается (фиксированный поток RNG).
        var probe = new CombatRandom(Seed);
        probe.NextUInt64();
        Assert.Equal(probe.NextUInt64(), random.NextUInt64());
    }

    [Fact]
    public void DodgeZero_NeverMisses_DodgeOne_AlwaysMisses()
    {
        var attacker = Fighter(attack: 100m, critChance: 0.5m);
        var sureHit = Fighter(dodge: 0m);
        var sureMiss = Fighter(dodge: 1m);
        var random = new CombatRandom(123456789UL);

        for (int i = 0; i < 300; i++)
        {
            Assert.True(CombatDamage.Resolve(attacker, sureHit, DamageType.Physical, random).Hit);
            Assert.True(CombatDamage.Resolve(attacker, sureMiss, DamageType.Physical, random).Dodged);
        }
    }

    // ---------- Воспроизводимость и границы профиля ----------

    [Fact]
    public void SameInputsAndSeed_ProduceSameStrikeJournal_DifferentSeedDiffers()
    {
        static CombatAttackResult[] Run(ulong seed)
        {
            var random = new CombatRandom(seed);
            var attacker = Fighter(attack: 30m, critChance: 0.25m);
            var defender = Fighter(armor: 5m, dodge: 0.3m);
            return Enumerable.Range(0, 100)
                .Select(_ => CombatDamage.Resolve(attacker, defender, DamageType.Physical, random))
                .ToArray();
        }

        Assert.Equal(Run(Seed), Run(Seed));
        Assert.NotEqual(Run(Seed), Run(Seed + 1));
    }

    [Fact]
    public void InvalidChances_AreRejected_NotSilentlyClamped()
    {
        // E8.2: шансы вне [0, 1] — ошибка профиля, а не «100 % уклонения».
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(dodge: 1.2m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(critChance: -0.1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(dodge: -0.0001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(critChance: 1.0001m));

        Assert.Equal(0m, Fighter(dodge: 0m).Dodge);
        Assert.Equal(1m, Fighter(critChance: 1m).CritChance);
    }

    [Fact]
    public void HealthBoundaries_AreValidated_AndDeadSnapshotIsAliveFalse()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(maxHealth: 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(maxHealth: -5m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(maxHealth: 100m, currentHealth: -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(maxHealth: 100m, currentHealth: 101m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatantStats.FromHero(WarriorGreen, currentHp: -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatantStats.FromHero(WarriorGreen, currentHp: 207.01m));

        var dead = Fighter(maxHealth: 100m, currentHealth: 0m);
        Assert.False(dead.IsAlive);
        Assert.Equal(0m, dead.CurrentHealth);

        var full = Fighter(maxHealth: 100m, currentHealth: 100m);
        Assert.True(full.IsAlive);
    }

    [Fact]
    public void NegativeAttackAndSpeed_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(attack: -0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fighter(attackSpeed: -1m));
        Assert.Equal(0m, Fighter(attackSpeed: 0m).AttackSpeed); // ASPD 0 допустим: боец не атакует (C03)
    }
}
