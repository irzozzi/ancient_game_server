using System.Globalization;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// Расчёт характеристик охотника (задача D08). Оракул — ячейки книги
/// `характеристики new  — 01.07.26.xlsx`: лист `Охотник (new)` (строки 6/7/155/667/923/1179/255/767/1023/1279,
/// баннеры 514/770/1026, строка формул звёзд 262) и свод `свод для аналитики` строки 45–59 (150 уровень ×
/// 12 звёзд). Лист `Охотник (new)` прочитан полностью: 4 редкости × 250 уровней, 13 000 сверок
/// ATK/HP/ASPD/CRIT/10 констант/POWER — 0 расхождений.
///
/// Единицы и округление — HERO-STATS-SPEC §8–§9: decimal без промежуточного округления,
/// в книге — только формат показа. Ячейки книги посчитаны в double, поэтому дробные поля
/// сверяются с относительным допуском 1e-12 (фактическое расхождение ≤ 1.3e-14), а целые
/// и доли, которые в книге точны (ASPD, ARM, MRES, HPREG, CRIT, DODGE, энергия),
/// проверяются на равенство.
///
/// Числа охотника не совпадают с воителем ни в базе, ни в константах редкости, поэтому
/// отдельный тест `HunterAndWarrior_...` фиксирует, что формулы не скопированы.
/// Тесты работают только с числами: ни контекста БД, ни контроллеров.
/// </summary>
public class HeroStatsHunterTests
{
    private const HeroClass Hunter = HeroClass.Hunter;

    // ---------- Примеры из книги: 1 уровень, 1 звезда ----------

    [Fact]
    public void Calculate_HunterGreenLevel1OneStar_EqualsBookRow6()
    {
        var stats = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Green, level: 1, stars: 1);

        // `Охотник (new)` E6:P6 — база класса; это не строка воителя (28/207/69/0.068/0.63).
        Assert.Equal(30m, stats.Attack);
        Assert.Equal(55, stats.AttackSpeed);
        Assert.Equal(0.05m, stats.CritChance);
        Assert.Equal(0.5m, stats.CritDamage);
        Assert.Equal(152m, stats.Health);
        Assert.Equal(5, stats.Armor);
        Assert.Equal(0, stats.MagicResist);
        Assert.Equal(0.02m, stats.Dodge);
        Assert.Equal(0, stats.HealthRegen);
        Assert.Equal(4m, stats.EnergyRegen);
        Assert.Equal(4m, stats.EnergyPerHit);
        Assert.Equal(0.4m, stats.EnergyPerDamage);
        // 0.32 × (12×30 + 0.24×152 + 3×55 + 5 + 0 + 0.02) = 181.28 — точно, без округления.
        Assert.Equal(181.28m, stats.Power);
    }

    [Fact]
    public void Calculate_HunterGreenLevel2OneStar_EqualsBookRow7()
    {
        var stats = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Green, level: 2, stars: 1);

        // 30 × 1.032 и 152 × 1.032 — конечные десятичные дроби, сравнение точное.
        Assert.Equal(30.96m, stats.Attack);
        Assert.Equal(156.864m, stats.Health);
        Assert.Equal(187.24895673856m, stats.Power);
        Assert.Equal(55, stats.AttackSpeed);
        Assert.Equal(0.05m, stats.CritChance);
        Assert.Equal(0.5m, stats.CritDamage);
    }

    // ---------- 1 уровень: четыре редкости (строки 6/518/774/1030) ----------

    [Theory]
    [InlineData(HeroRarity.Green, "30", "152", 5, 0, 0, "4", "4", "0.4", "181.28")]           // строка 6
    [InlineData(HeroRarity.Blue, "40.5", "205.2", 6, 2, 5, "4", "4", "0.4", "226.64576")]     // строка 518
    [InlineData(HeroRarity.Purple, "51", "258.4", 8, 3, 10, "3", "5", "0.7", "272.01152")]    // строка 774
    [InlineData(HeroRarity.Gold, "60", "304", 10, 3, 15, "3", "5", "0.7", "310.7136")]        // строка 1030
    public void Calculate_HunterLevel1OneStar_MatchesBookRowsForAllRarities(
        HeroRarity rarity, string attack, string health, int armor, int magicResist, int healthRegen,
        string energyRegen, string energyPerHit, string energyPerDamage, string power)
    {
        var stats = HeroStatsCalculator.Calculate(Hunter, rarity, level: 1, stars: 1);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
        Assert.Equal(armor, stats.Armor);
        Assert.Equal(magicResist, stats.MagicResist);
        Assert.Equal(healthRegen, stats.HealthRegen);       // 0 → 5 → 10 → 15: константа пары, не коэффициент
        Assert.Equal(Parse(energyRegen), stats.EnergyRegen);
        Assert.Equal(Parse(energyPerHit), stats.EnergyPerHit);
        Assert.Equal(Parse(energyPerDamage), stats.EnergyPerDamage);
        Assert.Equal(55, stats.AttackSpeed);                // ASPD зависит от класса, не от редкости
        Assert.Equal(0.05m, stats.CritChance);
        Assert.Equal(0.5m, stats.CritDamage);
        Assert.Equal(0.02m, stats.Dodge);
    }

    // ---------- 150 уровень: четыре редкости (строки 155/667/923/1179) ----------

    [Theory]
    [InlineData(HeroRarity.Green, "3276.39421999971", "16600.3973813318", 5, 0, 0, "35259.3770833248")]
    [InlineData(HeroRarity.Blue, "4423.1321969996", "22410.536464798", 6, 2, 5, "47554.3260087604")]
    [InlineData(HeroRarity.Purple, "5569.8701739995", "28220.6755482641", 8, 3, 10, "59849.2749341961")]
    [InlineData(HeroRarity.Gold, "6552.78843999941", "33200.7947626637", 10, 3, 15, "70387.3390965696")]
    public void Calculate_HunterLevel150OneStar_MatchesBookRowsForAllRarities(
        HeroRarity rarity, string attack, string health, int armor, int magicResist, int healthRegen, string power)
    {
        // Строки 155/667/923/1179: зелёный × 1 / 1.35 / 1.7 / 2 (B514/B770/B1026) на `1.032^149`.
        var stats = HeroStatsCalculator.Calculate(Hunter, rarity, level: 150, stars: 1);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
        Assert.Equal(armor, stats.Armor);
        Assert.Equal(magicResist, stats.MagicResist);
        Assert.Equal(healthRegen, stats.HealthRegen);
    }

    // ---------- 250 уровень: верхняя строка книги (255/767/1023/1279) ----------

    [Theory]
    [InlineData(HeroRarity.Green, "76447.9563726681", "387336.312288185", "1152688.47739299")]      // 255
    [InlineData(HeroRarity.Blue, "103204.741103102", "522904.021589049", "1556064.98671961")]       // 767
    [InlineData(HeroRarity.Purple, "129961.525833536", "658471.730889914", "1959441.49604622")]     // 1023
    [InlineData(HeroRarity.Gold, "152895.912745336", "774672.62457637", "2305192.1379239")]         // 1279
    public void Calculate_HunterLevel250OneStar_MatchesBookRowsForAllRarities(
        HeroRarity rarity, string attack, string health, string power)
    {
        // Верхняя граница книги: `1.032^249` — на ней double-расчёт теряет знаки (HERO-STATS-SPEC §12).
        var stats = HeroStatsCalculator.Calculate(Hunter, rarity, level: 250, stars: 1);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
    }

    // ---------- 150 уровень × 12 звёзд: свод `свод для аналитики` строки 45–59 ----------

    [Theory]
    [InlineData(HeroRarity.Green, "6880.42786199938", "34860.8345007969", 5, 0, 0, "73946.530446694")]     // D45/D50/D59
    [InlineData(HeroRarity.Blue, "9288.57761369917", "47062.1265760758", 6, 2, 5, "99763.246546909")]      // E45/E50/E59
    [InlineData(HeroRarity.Purple, "11696.727365399", "59263.4186513547", 8, 3, 10, "125579.962647124")]   // F45/F50/F59
    [InlineData(HeroRarity.Gold, "13760.8557239988", "69721.6690015937", 10, 3, 15, "147708.112959308")]   // G45/G50/G59
    public void Calculate_HunterLevel150TwelveStars_MatchesSummaryRows(
        HeroRarity rarity, string attack, string health, int armor, int magicResist, int healthRegen, string power)
    {
        var stats = HeroStatsCalculator.Calculate(Hunter, rarity, level: 150, stars: 12);

        AssertBookValue(Parse(attack), stats.Attack, nameof(stats.Attack));
        AssertBookValue(Parse(health), stats.Health, nameof(stats.Health));
        AssertBookValue(Parse(power), stats.Power, nameof(stats.Power));
        Assert.Equal(77, stats.AttackSpeed);          // 55 + 2 × 11 (свод E46:G46 = 77)
        Assert.Equal(0.16m, stats.CritChance);        // 0.05 + 0.01 × 11 (свод E47:G47)
        Assert.Equal(0.61m, stats.CritDamage);        // 0.5 + 0.01 × 11 (свод E48:G48)
        Assert.Equal(armor, stats.Armor);
        Assert.Equal(magicResist, stats.MagicResist);
        Assert.Equal(healthRegen, stats.HealthRegen);
        Assert.Equal(0.02m, stats.Dodge);
    }

    [Theory]
    [InlineData(HeroRarity.Green, "4", "4", "0.4")]      // строка 6 и баннер 514 (в `rare` нет N/O/P)
    [InlineData(HeroRarity.Blue, "4", "4", "0.4")]
    [InlineData(HeroRarity.Purple, "3", "5", "0.7")]     // баннер 770: N770/O770/P770
    [InlineData(HeroRarity.Gold, "3", "5", "0.7")]       // баннер 1026: N1026/O1026/P1026
    public void Calculate_HunterEnergy_FollowsClassSheetBanners(
        HeroRarity rarity, string energyRegen, string energyPerHit, string energyPerDamage)
    {
        // Энергия — зашитая константа пары «класс × редкость». На `mythical`/`divine` лист даёт
        // 3/5/0.7 (ячейки 774 и 1030 ссылаются на баннеры 770/1026), тогда как `свод для аналитики`
        // строки 56–58 для охотника повторяет зелёные 4/4/0.4. Источник — лист класса (как в
        // HERO-STATS-SPEC §11); расхождение свода вынесено в отчёт D08.
        var stats = HeroStatsCalculator.Calculate(Hunter, rarity, level: 150, stars: 12);

        Assert.Equal(Parse(energyRegen), stats.EnergyRegen);
        Assert.Equal(Parse(energyPerHit), stats.EnergyPerHit);
        Assert.Equal(Parse(energyPerDamage), stats.EnergyPerDamage);
    }

    // ---------- Формулы звёзд строки 262 ----------

    [Fact]
    public void Calculate_HunterGoldLevel1TwelveStars_MatchesRow262Formulas()
    {
        var stats = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Gold, level: 1, stars: 12);

        // `E262 = E6 × VLOOKUP($F$258,$V:$W,2)`: 60 × 2.1 = 126; `I262`: 304 × 2.1 = 638.4;
        // `F262 = F6 + VLOOKUP(...,$V:$X,3) × 2`: 55 + 22 = 77; `G262`/`H262`: + 1 п.п. за звезду.
        Assert.Equal(126m, stats.Attack);
        Assert.Equal(638.4m, stats.Health);
        Assert.Equal(77, stats.AttackSpeed);
        Assert.Equal(0.16m, stats.CritChance);
        Assert.Equal(0.61m, stats.CritDamage);
        Assert.Equal(10, stats.Armor);                // `J262 = J6` — звёзды броню не меняют
        Assert.Equal(3, stats.MagicResist);
        Assert.Equal(15, stats.HealthRegen);
        // 0.32 × (12×126 + 0.24×638.4 + 3×77 + 10 + 3 + 0.02) = 610.95552 — точно.
        Assert.Equal(610.95552m, stats.Power);
    }


    // ---------- Нет копирования формул воителя ----------

    [Fact]
    public void HunterAndWarrior_HaveOwnClassBaseAndOwnRarityConstants()
    {
        var hunterGreen = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Green, level: 1, stars: 1);
        var warriorGreen = HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Green, level: 1, stars: 1);
        var hunterGold = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Gold, level: 1, stars: 1);
        var warriorGold = HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Gold, level: 1, stars: 1);

        // База класса: строка 6 своего листа (30/152/55/0.05/0.5 против 28/207/69/0.068/0.63).
        Assert.Equal(30m, hunterGreen.Attack);
        Assert.Equal(152m, hunterGreen.Health);
        Assert.Equal(55, hunterGreen.AttackSpeed);
        Assert.Equal(0.05m, hunterGreen.CritChance);
        Assert.Equal(0.5m, hunterGreen.CritDamage);
        Assert.Equal(28m, warriorGreen.Attack);
        Assert.Equal(207m, warriorGreen.Health);
        Assert.Equal(69, warriorGreen.AttackSpeed);
        Assert.Equal(0.068m, warriorGreen.CritChance);
        Assert.Equal(0.63m, warriorGreen.CritDamage);
        Assert.NotEqual(warriorGreen.Power, hunterGreen.Power);   // 195.4272 против 181.28

        // Константы пары «класс × редкость»: `divine` охотника 10/3/0.02/15 против 15/9/0.03/2 воителя.
        Assert.Equal(10, hunterGold.Armor);
        Assert.Equal(3, hunterGold.MagicResist);
        Assert.Equal(0.02m, hunterGold.Dodge);
        Assert.Equal(15, hunterGold.HealthRegen);
        Assert.Equal(15, warriorGold.Armor);
        Assert.Equal(9, warriorGold.MagicResist);
        Assert.Equal(0.03m, warriorGold.Dodge);
        Assert.Equal(2, warriorGold.HealthRegen);
    }

    [Fact]
    public void Calculate_HunterLevel250TwelveStars_KeepsStarAndLevelFactorsSeparate()
    {
        var oneStar = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Gold, level: 250, stars: 1);
        var twelveStars = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Gold, level: 250, stars: 12);

        // ATK/HP: звёздный множитель 2.1 поверх того же уровня (коммутирует с 1.032^249).
        AssertBookValue(oneStar.Attack * 2.1m, twelveStars.Attack, nameof(twelveStars.Attack));
        AssertBookValue(oneStar.Health * 2.1m, twelveStars.Health, nameof(twelveStars.Health));
        Assert.Equal(77, twelveStars.AttackSpeed);
        Assert.Equal(0.16m, twelveStars.CritChance);
        Assert.Equal(0.61m, twelveStars.CritDamage);
        // Мощь пересчитывается по уже изменённым ATK/HP/ASPD (`Q262`), а не умножается на коэффициент звезды.
        decimal expectedPower = 0.32m
            * (12m * twelveStars.Attack + 0.24m * twelveStars.Health + 3m * twelveStars.AttackSpeed
                + twelveStars.Armor + twelveStars.MagicResist + twelveStars.Dodge)
            * (1m + 0.0103m * 249m);
        AssertBookValue(expectedPower, twelveStars.Power, nameof(twelveStars.Power));
        Assert.True(twelveStars.Power < oneStar.Power * 2.1m);
        Assert.True(twelveStars.Power > oneStar.Power * 2m);
    }

    [Fact]
    public void Calculate_HunterNonLevelFields_DoNotChangeBetweenLevel1And250()
    {
        var low = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Purple, level: 1, stars: 7);
        var high = HeroStatsCalculator.Calculate(Hunter, HeroRarity.Purple, level: 250, stars: 7);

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

    // ---------- Границы входа ----------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(251)]
    [InlineData(int.MaxValue)]
    public void Calculate_HunterWithLevelOutsideBookRange_Throws(int level)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Hunter, HeroRarity.Green, level, stars: 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(13)]
    [InlineData(int.MaxValue)]
    public void Calculate_HunterWithStarsOutsideBookRange_Throws(int stars)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Hunter, HeroRarity.Green, level: 1, stars));
    }

    [Fact]
    public void Calculate_HunterWithUnknownRarity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate(Hunter, (HeroRarity)99, level: 1, stars: 1));
    }

    [Fact]
    public void Calculate_WithSorcererOrHealer_ThrowsInsteadOfReturningZeros()
    {
        // Чародей и Целитель — отдельные проходы D08; значений из книги для них ещё нет.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => HeroStatsCalculator.Calculate((HeroClass)3, HeroRarity.Green, level: 1, stars: 1));
    }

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
