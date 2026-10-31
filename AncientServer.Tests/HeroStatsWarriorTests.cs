using System.Globalization;
using System.Reflection;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// Расчёт характеристик воителя (задача D07). Оракул — ячейки книги
/// `характеристики new  — 01.07.26.xlsx` (лист `Воитель (new)`, строки 6/7/255/518/667/767/1023/1030/1279)
/// и свод `свод для аналитики` (строки 22–40), перечисленные в ai-memory/HERO-STATS-SPEC.md §11–§12.
///
/// Единицы и округление согласованы так: значения хранятся в decimal без промежуточного
/// округления (HERO-STATS-SPEC §9), в книге — только формат показа. Ячейки книги посчитаны
/// в double, поэтому сверка дробных полей идёт с относительным допуском 1e-12: фактическое
/// расхождение в проверенных точках не больше 4e-15, а целые и доли, которые в книге точны
/// (ASPD, ARM, MRES, HPREG, CRIT, DODGE), проверяются на равенство.
///
/// Тесты работают только с числами: ни контекста БД, ни контроллеров.
/// </summary>
public class HeroStatsWarriorTests
{
    private const HeroClass Warrior = HeroClass.Warrior;

    // ---------- Примеры из книги (HERO-STATS-SPEC §12, E1–E4) ----------

    [Fact]
    public void Calculate_WarriorGreenLevel1OneStar_EqualsBookRow6()
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Green, level: 1, stars: 1);

        Assert.Equal(28m, stats.Attack);
        Assert.Equal(69, stats.AttackSpeed);
        Assert.Equal(0.068m, stats.CritChance);
        Assert.Equal(0.63m, stats.CritDamage);
        Assert.Equal(207m, stats.Health);
        Assert.Equal(12, stats.Armor);
        Assert.Equal(6, stats.MagicResist);
        Assert.Equal(0.03m, stats.Dodge);
        Assert.Equal(0, stats.HealthRegen);
        Assert.Equal(3m, stats.EnergyRegen);
        Assert.Equal(5m, stats.EnergyPerHit);
        Assert.Equal(0.7m, stats.EnergyPerDamage);
        // E1: 0.32 × (12×28 + 0.24×207 + 3×69 + 12 + 6 + 0.03) = 195.4272 — точно, без округления.
        Assert.Equal(195.4272m, stats.Power);
    }

    [Fact]
    public void Calculate_WarriorGreenLevel2OneStar_EqualsBookRow7()
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Green, level: 2, stars: 1);

        // E2: 28 × 1.032 и 207 × 1.032 — конечные десятичные дроби, поэтому сравнение точное.
        Assert.Equal(28.896m, stats.Attack);
        Assert.Equal(213.624m, stats.Health);
        Assert.Equal(201.43014180096m, stats.Power);
        Assert.Equal(69, stats.AttackSpeed);
    }

    [Fact]
    public void Calculate_WarriorBlueLevel150OneStar_EqualsBookRow667()
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Blue, level: 150, stars: 1);

        // E3: зелёный L150 × 1.35 (B514). В книге 4128.25671719963 / 30519.6121592973.
        AssertBookValue(4128.25671719963m, stats.Attack, nameof(stats.Attack));
        AssertBookValue(30519.6121592973m, stats.Health, nameof(stats.Health));
        AssertBookValue(46306.590457495m, stats.Power, nameof(stats.Power));
        Assert.Equal(69, stats.AttackSpeed);
        Assert.Equal(13, stats.Armor);
        Assert.Equal(7, stats.MagicResist);
        Assert.Equal(1, stats.HealthRegen);
        Assert.Equal(0.03m, stats.Dodge);
    }

    [Fact]
    public void Calculate_WarriorGoldLevel150TwelveStars_EqualsSummaryRows25To39()
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 150, stars: 12);

        // E4: свод `свод для аналитики`, колонка G (золотой), 150 уровень × 12 звёзд.
        AssertBookValue(12843.4653423989m, stats.Attack, nameof(stats.Attack));
        AssertBookValue(94949.9044955915m, stats.Health, nameof(stats.Health));
        AssertBookValue(143732.974938731m, stats.Power, nameof(stats.Power));
        Assert.Equal(91, stats.AttackSpeed);       // 69 + 2 × 11
        Assert.Equal(0.178m, stats.CritChance);    // 0.068 + 0.01 × 11
        Assert.Equal(0.74m, stats.CritDamage);     // 0.63 + 0.01 × 11
        Assert.Equal(15, stats.Armor);
        Assert.Equal(9, stats.MagicResist);
        Assert.Equal(2, stats.HealthRegen);        // звёзды HPREG не меняют (M518 = $M$514)
    }

    // ---------- Крайние уровни и редкости ----------

    [Theory]
    [InlineData(HeroRarity.Green, "28", "207", 12, 6, 0, "195.4272")]        // строка 6
    [InlineData(HeroRarity.Blue, "37.8", "279.45", 13, 7, 1, "239.26336")]   // строка 518
    [InlineData(HeroRarity.Purple, "47.6", "351.9", 14, 8, 2, "283.09952")]  // строка 774
    [InlineData(HeroRarity.Gold, "56", "414", 15, 9, 2, "320.7648")]         // строка 1030
    public void Calculate_Level1OneStar_MatchesBookRowsForAllRarities(
        HeroRarity rarity, string attack, string health, int armor, int magicResist,
        int healthRegen, string power)
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, rarity, level: 1, stars: 1);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
        Assert.Equal(armor, stats.Armor);
        Assert.Equal(magicResist, stats.MagicResist);
        Assert.Equal(healthRegen, stats.HealthRegen);
        Assert.Equal(69, stats.AttackSpeed);
        Assert.Equal(0.068m, stats.CritChance);
        Assert.Equal(0.63m, stats.CritDamage);
        Assert.Equal(0.03m, stats.Dodge);
        Assert.Equal(3m, stats.EnergyRegen);
        Assert.Equal(5m, stats.EnergyPerHit);
        Assert.Equal(0.7m, stats.EnergyPerDamage);
    }

    [Theory]
    [InlineData(HeroRarity.Green, "71351.4259478236", "527490.898971409", "1121357.61125462")]   // строка 255
    [InlineData(HeroRarity.Blue, "96324.4250295618", "712112.713611403", "1513745.21418435")]     // строка 767
    [InlineData(HeroRarity.Purple, "121297.4241113", "896734.528251396", "1906132.81711407")]     // строка 1023
    [InlineData(HeroRarity.Gold, "142702.851895647", "1054981.79794282", "2242465.37411212")]     // строка 1279
    public void Calculate_Level250OneStar_MatchesBookRowsForAllRarities(
        HeroRarity rarity, string attack, string health, string power)
    {
        // Верхняя граница книги: `1.032^249` — именно на ней double-расчёт теряет знаки (§12 E5).
        var stats = HeroStatsCalculator.Calculate(Warrior, rarity, level: 250, stars: 1);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
    }

    [Theory]
    [InlineData(HeroRarity.Green, "6421.73267119943", "47474.9522477957", "71982.0819559255")]   // свод D25/D30/D39
    [InlineData(HeroRarity.Blue, "8669.33910611923", "64091.1855345243", "97094.8133895075")]    // свод E25/E30/E39
    [InlineData(HeroRarity.Purple, "10916.945541039", "80707.4188212528", "122207.544823089")]   // свод F25/F30/F39
    [InlineData(HeroRarity.Gold, "12843.4653423989", "94949.9044955915", "143732.974938731")]    // свод G25/G30/G39
    public void Calculate_Level150TwelveStars_MatchesSummaryRows(
        HeroRarity rarity, string attack, string health, string power)
    {
        // Свод подтверждает звёздную модель и мощь на всех четырёх редкостях: 150 уровень × 12 звёзд.
        var stats = HeroStatsCalculator.Calculate(Warrior, rarity, level: 150, stars: 12);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
        Assert.Equal(91, stats.AttackSpeed);
        Assert.Equal(0.178m, stats.CritChance);
        Assert.Equal(0.74m, stats.CritDamage);
    }

    [Fact]
    public void Calculate_WarriorGoldLevel1TwelveStars_MatchesStarFormulasRow262()
    {
        var stats = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 1, stars: 12);

        // Формулы строки 262: ATK/HP × 2.1, ASPD + 2 × 11, CRIT + 0.01 × 11; 56 × 2.1 = 117.6.
        Assert.Equal(117.6m, stats.Attack);
        Assert.Equal(869.4m, stats.Health);
        Assert.Equal(91, stats.AttackSpeed);
        Assert.Equal(0.178m, stats.CritChance);
        Assert.Equal(0.74m, stats.CritDamage);
        // 0.32 × (12×117.6 + 0.24×869.4 + 3×91 + 15 + 9 + 0.03) = 613.40352 — точно.
        Assert.Equal(613.40352m, stats.Power);
    }

    [Fact]
    public void Calculate_WarriorLevel250TwelveStars_KeepsStarAndLevelFactorsSeparate()
    {
        var oneStar = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 250, stars: 1);
        var twelveStars = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 250, stars: 12);

        // ATK/HP: звёздный множитель 2.1 поверх того же уровня (коммутирует с 1.032^249).
        AssertBookValue(oneStar.Attack * 2.1m, twelveStars.Attack, nameof(twelveStars.Attack));
        AssertBookValue(oneStar.Health * 2.1m, twelveStars.Health, nameof(twelveStars.Health));
        Assert.Equal(91, twelveStars.AttackSpeed);
        Assert.Equal(0.178m, twelveStars.CritChance);
        Assert.Equal(0.74m, twelveStars.CritDamage);
        // Мощь пересчитывается по уже изменённым ATK/HP/ASPD (Q518), а не умножается на коэффициент
        // звезды: ATK/HP дают ×2.1, но ASPD/ARM/MRES/DODGE звёздами не масштабируются, поэтому
        // итог строго меньше 2.1 × мощь на одной звезде.
        decimal expectedPower = 0.32m
            * (12m * twelveStars.Attack + 0.24m * twelveStars.Health + 3m * twelveStars.AttackSpeed
                + twelveStars.Armor + twelveStars.MagicResist + twelveStars.Dodge)
            * (1m + 0.0103m * 249m);
        AssertBookValue(expectedPower, twelveStars.Power, nameof(twelveStars.Power));
        Assert.True(twelveStars.Power < oneStar.Power * 2.1m);
        Assert.True(twelveStars.Power > oneStar.Power * 2m);
    }

    [Fact]
    public void Calculate_NonLevelFields_DoNotChangeBetweenLevel1And250()
    {
        var low = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 1, stars: 7);
        var high = HeroStatsCalculator.Calculate(Warrior, HeroRarity.Gold, level: 250, stars: 7);

        // Уровень двигает только ATK, HP и POWER (через ATK/HP); остальные 10 полей постоянны.
        Assert.Equal(low.AttackSpeed, high.AttackSpeed);
        Assert.Equal(low.CritChance, high.CritChance);
        Assert.Equal(low.CritDamage, high.CritDamage);
        Assert.Equal(low.Armor, high.Armor);
        Assert.Equal(low.MagicResist, high.MagicResist);
        Assert.Equal(low.Dodge, high.Dodge);
        Assert.Equal(low.HealthRegen, high.HealthRegen);
        Assert.Equal(low.EnergyRegen, high.EnergyRegen);
        Assert.Equal(low.EnergyPerHit, high.EnergyPerHit);
        Assert.Equal(low.EnergyPerDamage, high.EnergyPerDamage);
        Assert.True(high.Attack > low.Attack);
        Assert.True(high.Health > low.Health);
        Assert.True(high.Power > low.Power);
    }

    [Fact]
    public void LevelMultiplier_AndStarMultiplier_UseBookSteps()
    {
        Assert.Equal(1m, HeroStatsCalculator.LevelMultiplier(1));
        Assert.Equal(1.032m, HeroStatsCalculator.LevelMultiplier(2));
        Assert.Equal(1m, HeroStatsCalculator.StarMultiplier(1));
        Assert.Equal(1.1m, HeroStatsCalculator.StarMultiplier(2));
        Assert.Equal(2.1m, HeroStatsCalculator.StarMultiplier(12));
    }

    // ---------- Границы входа ----------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(251)]
    [InlineData(int.MaxValue)]
    public void Calculate_WithLevelOutsideBookRange_Throws(int level)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Warrior, HeroRarity.Green, level, stars: 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(13)]
    [InlineData(int.MaxValue)]
    public void Calculate_WithStarsOutsideBookRange_Throws(int stars)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Warrior, HeroRarity.Green, level: 1, stars));
    }

    [Fact]
    public void Calculate_WithUnknownRarity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Warrior, (HeroRarity)99, level: 1, stars: 1));
    }

    [Fact]
    public void Calculate_WithClassWithoutBookData_ThrowsInsteadOfReturningZeros()
    {
        // Чародей и Целитель ещё не перенесены (D07 — воитель, D08 — охотник):
        // значений из книги нет, нули были бы выдумкой.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate((HeroClass)99, HeroRarity.Green, level: 1, stars: 1));
    }

    // ---------- Чистота расчёта: без БД и без состояния ----------

    [Fact]
    public void Calculator_IsStatelessAndDoesNotTouchDatabase()
    {
        var type = typeof(HeroStatsCalculator);

        Assert.True(type.IsAbstract && type.IsSealed, "HeroStatsCalculator должен быть статическим классом");
        Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.True(typeof(HeroStats).IsValueType, "HeroStats должен быть значимым типом без ссылок на сущности");

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            Assert.False(IsDatabaseType(method.ReturnType), $"{method.Name}: результат ссылается на тип БД");

            foreach (var parameter in method.GetParameters())
            {
                Assert.True(
                    parameter.ParameterType.IsValueType,
                    $"{method.Name}: параметр {parameter.Name} должен быть значением, а не {parameter.ParameterType}");
                Assert.False(
                    IsDatabaseType(parameter.ParameterType),
                    $"{method.Name}: параметр {parameter.Name} ссылается на тип БД");
            }
        }
    }

    private static bool IsDatabaseType(Type type) =>
        typeof(DbContext).IsAssignableFrom(type)
        || (type.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ?? false);

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>
    /// Сверка с ячейкой книги: относительный допуск 1e-12 на double-погрешность источника.
    /// </summary>
    private static void AssertBookValue(decimal expected, decimal actual, string field)
    {
        decimal allowed = Math.Abs(expected) * 1e-12m;
        Assert.True(
            Math.Abs(actual - expected) <= allowed,
            $"{field}: в книге {expected}, расчёт {actual} (допуск {allowed})");
    }
}
