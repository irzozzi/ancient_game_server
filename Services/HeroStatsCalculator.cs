using System;

namespace AncientServer.Services
{
    /// <summary>
    /// Класс героя (задачи D07, D08). Русские названия — как в реестре героев: `Воитель`,
    /// `Охотник`, `Чародей`, `Целитель`. Значения переносятся по одному классу за проход
    /// (D07 — воитель; D08 — охотник, чародей, целитель). Все четыре класса перенесены из своих
    /// листов; значения других классов не копируются.
    /// </summary>
    public enum HeroClass
    {
        /// <summary>Воитель — лист `Воитель (new)` книги характеристик.</summary>
        Warrior = 1,

        /// <summary>Охотник — лист `Охотник (new)` книги характеристик.</summary>
        Hunter = 2,
        Sorcerer = 3,
        Healer = 4,
    }

    /// <summary>
    /// Редкость героя. Соответствие книге: Green = `зеленый` (блок `Базовый`),
    /// Blue = `синий` (`rare`), Purple = `фиолетовый` (`mythical`), Gold = `золотой` (`divine`).
    /// </summary>
    public enum HeroRarity
    {
        /// <summary>Зелёный: коэффициент 1, звёздный блок `Базовый`.</summary>
        Green = 1,

        /// <summary>Синий: коэффициент 1.35 (в книге блок `rare`).</summary>
        Blue = 2,

        /// <summary>Фиолетовый: коэффициент 1.7 (в книге блок `mythical`).</summary>
        Purple = 3,

        /// <summary>Золотой: коэффициент 2 (в книге блок `divine`).</summary>
        Gold = 4,
    }

    /// <summary>
    /// Характеристики героя на одном уровне и с одним числом звёзд. Содержит только числа:
    /// ни сущностей, ни контекста БД, поэтому значение можно посчитать и сравнить без базы.
    ///
    /// Единицы — по ai-memory/HERO-STATS-SPEC.md §8: `CritChance`, `CritDamage`, `Dodge` — доли
    /// от 1 (0.068 = 6.8%), остальные поля — баллы характеристики (`Attack`, `Health`,
    /// `Armor`, `MagicResist`), атаки в минуту (`AttackSpeed`), HP/энергия за секунду
    /// (`HealthRegen`, `EnergyRegen`), энергия за удар и за полученный урон
    /// (`EnergyPerHit`, `EnergyPerDamage`), безразмерный индекс (`Power`).
    /// Коды единиц для этих путей в CONTENT-SCHEMA ещё не утверждены — при упаковке контента
    /// они идут в `unconfirmedPaths`.
    ///
    /// Округления нет: значения несут точность расчёта (decimal). Округление до целых
    /// в книге — только формат показа и к расчёту не применяется.
    /// </summary>
    public readonly record struct HeroStats(
        decimal Attack,
        int AttackSpeed,
        decimal CritChance,
        decimal CritDamage,
        decimal Health,
        int Armor,
        int MagicResist,
        decimal Dodge,
        int HealthRegen,
        decimal EnergyRegen,
        decimal EnergyPerHit,
        decimal EnergyPerDamage,
        decimal Power);

    /// <summary>
    /// Расчёт характеристик героя по уровню и звёздам (задачи D07, D08). Чистый расчёт:
    /// не читает и не пишет БД, не зависит от времени, случайности и конфигурации.
    ///
    /// Источник чисел — `характеристики new  — 01.07.26.xlsx`
    /// (sha256 286a5b5130e336446451da20de28e2b57a5ffa5e2e67edc876e7e1113f8c3dcc, листы
    /// `Воитель (new)`, `Охотник (new)`, `Чародей (new)` и `Целитель (new)`), формулы и единицы — ai-memory/HERO-STATS-SPEC.md
    /// §5–§9, §11–§12:
    /// <list type="bullet">
    /// <item>`ATK(L,s) = ATK(1) × коэф. редкости × 1.032^(L−1) × (1 + 0.1(s−1))`, то же для HP
    /// (книга: `E518 = E6*$B$514*VLOOKUP(...)`, шаг `C2`/`D` = 1.032, таблица звёзд `V3:W15`);</item>
    /// <item>`ASPD(s) = ASPD(1) + 2(s−1)`, `CRIT_CH(s) = CRIT_CH(1) + 0.01(s−1)`,
    /// `CRIT_DMG(s)` — так же (книга: формулы строк 262/518/774/1030);</item>
    /// <item>`ARM`, `MRES`, `DODGE`, `HPREG` и энергия — зашитые константы пары «класс × редкость»
    /// (баннеры 514/770/1026 и строка 6), а не результат коэффициента редкости;</item>
    /// <item>`POWER = 0.32 × (12·ATK + 0.24·HP + 3·ASPD + ARM + MRES + DODGE) × (1 + 0.0103(L−1))`
    /// по уже пересчитанным ATK/HP/ASPD (книга: колонка `Q`, формулы `Q6`, `Q518`).</item>
    /// </list>
    /// Уровень 1…250 и звёзды 1…12 — границы строк книги. Значения считаются в decimal без
    /// промежуточного округления: `1.032^249` через `double`/`float` теряет точность
    /// (HERO-STATS-SPEC §9, §12 E5).
    /// </summary>
    public static class HeroStatsCalculator
    {
        /// <summary>Минимальный уровень героя (первая строка блока книги).</summary>
        public const int MinLevel = 1;

        /// <summary>Максимальный уровень героя: блоки книги содержат уровни 1…250.</summary>
        public const int MaxLevel = 250;

        /// <summary>Минимальное число звёзд.</summary>
        public const int MinStars = 1;

        /// <summary>Максимальное число звёзд: таблица `V3:W15` даёт 12 звёзд (коэффициент 2.1).</summary>
        public const int MaxStars = 12;

        /// <summary>Шаг роста за уровень: `Инструкция` E5:E6 «Между уровнями» = 0.032, множитель 1.032.</summary>
        public const decimal LevelGrowthStep = 0.032m;

        /// <summary>Прибавка коэффициента за звезду выше первой: `V3:W15` и формула строки 262.</summary>
        public const decimal StarGrowthStep = 0.1m;

        /// <summary>Прибавка скорости атаки за звезду выше первой (формула `F262`).</summary>
        public const int AttackSpeedPerStar = 2;

        /// <summary>
        /// Прибавка критического шанса и критического урона за звезду выше первой (формулы
        /// `G262`/`H262`): в книге `×1%`, то есть 1 процентный пункт = 0.01 в долях, а не 0.1.
        /// </summary>
        public const decimal CritBonusPerStar = 0.01m;

        /// <summary>Общий множитель «общей мощи» (формула `Q6`).</summary>
        public const decimal PowerWeight = 0.32m;

        /// <summary>Вес силы атаки в «общей мощи» (формула `Q6`).</summary>
        public const decimal PowerAttackWeight = 12m;

        /// <summary>Вес здоровья в «общей мощи» (формула `Q6`).</summary>
        public const decimal PowerHealthWeight = 0.24m;

        /// <summary>Вес скорости атаки в «общей мощи» (формула `Q6`).</summary>
        public const decimal PowerAttackSpeedWeight = 3m;

        /// <summary>Множитель уровня в «общей мощи»: `1 + 0.0103 × (L − 1)` (формула `Q6`).</summary>
        public const decimal PowerLevelStep = 0.0103m;

        /// <summary>
        /// Базовые характеристики класса на 1 уровне с 1 звездой — строка 6 листа класса
        /// (`E6:P6`: ATK, ASPD, CRIT_CH, CRIT_DMG, HP). От редкости не зависят: редкость
        /// добавляет коэффициент к ATK/HP и собственные константы ARM/MRES/DODGE/HPREG/энергии.
        /// </summary>
        private readonly record struct ClassBaseStats(
            decimal Attack,
            decimal Health,
            int AttackSpeed,
            decimal CritChance,
            decimal CritDamage);

        /// <summary>
        /// Константы пары «класс × редкость»: коэффициент только для ATK/HP (S1 E1:H3,
        /// `B514`/`B770`/`B1026`) и зашитые значения ARM/MRES/DODGE/HPREG/энергии
        /// (баннеры 514/770/1026, строка 6). Выводить эти поля коэффициентом редкости нельзя:
        /// у Охотника HPREG растёт 0→5→10→15, а энергия на `mythical`/`divine` — 3/5/0.7
        /// вместо 4/4/0.4.
        /// </summary>
        private readonly record struct RarityProfile(
            decimal AttackHealthMultiplier,
            int Armor,
            int MagicResist,
            decimal Dodge,
            int HealthRegen,
            decimal EnergyRegen,
            decimal EnergyPerHit,
            decimal EnergyPerDamage);

        /// <summary>
        /// Характеристики героя на уровне <paramref name="level"/> с числом звёзд <paramref name="stars"/>.
        /// Ничего не сохраняет и не кэширует: результат зависит только от аргументов.
        /// </summary>
        /// <param name="heroClass">
        /// Класс героя: воитель (D07), охотник, чародей или целитель (D08).
        /// </param>
        /// <param name="rarity">Редкость: от неё зависят ATK/HP и константы пары «класс × редкость».</param>
        /// <param name="level">Уровень 1…250 включительно.</param>
        /// <param name="stars">Число звёзд 1…12 включительно.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Уровень или звёзды вне границ книги, неизвестная редкость, класс без перенесённых данных.
        /// </exception>
        public static HeroStats Calculate(HeroClass heroClass, HeroRarity rarity, int level, int stars)
        {
            EnsureLevel(level);
            EnsureStars(stars);

            // Неизвестный класс — не «нули» и не догадка: значений из книги для него нет.
            ClassBaseStats baseStats = ClassBaseStatsOf(heroClass);
            RarityProfile profile = RarityProfileOf(heroClass, rarity);

            decimal levelFactor = LevelMultiplier(level);
            decimal starFactor = StarMultiplier(stars);

            decimal attack = baseStats.Attack * profile.AttackHealthMultiplier * levelFactor * starFactor;
            decimal health = baseStats.Health * profile.AttackHealthMultiplier * levelFactor * starFactor;
            int attackSpeed = baseStats.AttackSpeed + AttackSpeedPerStar * (stars - 1);
            decimal starBonus = CritBonusPerStar * (stars - 1);
            decimal critChance = baseStats.CritChance + starBonus;
            decimal critDamage = baseStats.CritDamage + starBonus;

            decimal power = CalculatePower(
                attack, health, attackSpeed, profile.Armor, profile.MagicResist, profile.Dodge, level);

            return new HeroStats(
                Attack: attack,
                AttackSpeed: attackSpeed,
                CritChance: critChance,
                CritDamage: critDamage,
                Health: health,
                Armor: profile.Armor,
                MagicResist: profile.MagicResist,
                Dodge: profile.Dodge,
                HealthRegen: profile.HealthRegen,
                EnergyRegen: profile.EnergyRegen,
                EnergyPerHit: profile.EnergyPerHit,
                EnergyPerDamage: profile.EnergyPerDamage,
                Power: power);
        }

        /// <summary>Множитель уровня `1.032^(level−1)` (книга: колонка `D` блока `Базовый`).</summary>
        /// <exception cref="ArgumentOutOfRangeException">Уровень вне 1…250.</exception>
        public static decimal LevelMultiplier(int level)
        {
            EnsureLevel(level);

            // decimal возводится в целую степень повторным умножением: 249 шагов, точность
            // 28–29 значащих цифр, тогда как Math.Pow(double) на 1.032^249 теряет знаки (§12 E5).
            decimal factor = 1m;
            decimal step = 1m + LevelGrowthStep;
            for (int i = 1; i < level; i++)
                factor *= step;

            return factor;
        }

        /// <summary>Множитель звёзд `1 + 0.1 × (stars − 1)` (книга: таблица `V3:W15`).</summary>
        /// <exception cref="ArgumentOutOfRangeException">Звёзды вне 1…12.</exception>
        public static decimal StarMultiplier(int stars)
        {
            EnsureStars(stars);
            return 1m + StarGrowthStep * (stars - 1);
        }

        /// <summary>«Общая мощь» по формуле колонки `Q` книги.</summary>
        private static decimal CalculatePower(
            decimal attack,
            decimal health,
            int attackSpeed,
            int armor,
            int magicResist,
            decimal dodge,
            int level)
        {
            decimal stats = PowerAttackWeight * attack
                + PowerHealthWeight * health
                + PowerAttackSpeedWeight * attackSpeed
                + armor + magicResist + dodge;
            decimal levelFactor = 1m + PowerLevelStep * (level - 1);

            return PowerWeight * stats * levelFactor;
        }

        /// <summary>
        /// База класса на 1 уровне: строка 6 листа класса (`E6:P6`). Каждое число взято из
        /// своего листа; из другого класса ничего не выводится.
        /// </summary>
        private static ClassBaseStats ClassBaseStatsOf(HeroClass heroClass) => heroClass switch
        {
            // `Воитель (new)`, строка 6: ATK 28, HP 207, ASPD 69, CRIT_CH 0.068, CRIT_DMG 0.63.
            HeroClass.Warrior => new ClassBaseStats(28m, 207m, 69, 0.068m, 0.63m),
            // `Охотник (new)`, строка 6: ATK 30, HP 152, ASPD 55, CRIT_CH 0.05, CRIT_DMG 0.5.
            HeroClass.Hunter => new ClassBaseStats(30m, 152m, 55, 0.05m, 0.5m),
            HeroClass.Sorcerer => new ClassBaseStats(26m, 140m, 53, 0.068m, 0.5m),
            HeroClass.Healer => new ClassBaseStats(24m, 157m, 50, 0.068m, 0.5m),
            _ => throw new ArgumentOutOfRangeException(
                nameof(heroClass), heroClass,
                "Неизвестный класс героя."),
        };

        private static RarityProfile RarityProfileOf(HeroClass heroClass, HeroRarity rarity) => (heroClass, rarity) switch
        {
            // Воитель, строка 6 `Базовый`: ATK 28, HP 207, ARM 12, MRES 6, DODGE 0.03, HPREG 0, энергия 3/5/0.7.
            (HeroClass.Warrior, HeroRarity.Green) => new RarityProfile(1m, 12, 6, 0.03m, 0, 3m, 5m, 0.7m),
            // `rare`: B514 = 1.35, ARM 13, MRES 7, DODGE 0.03, HPREG 1, энергия 3/5/0.7.
            (HeroClass.Warrior, HeroRarity.Blue) => new RarityProfile(1.35m, 13, 7, 0.03m, 1, 3m, 5m, 0.7m),
            // `mythical`: B770 = 1.7, ARM 14, MRES 8, DODGE 0.03, HPREG 2, энергия 3/5/0.7.
            (HeroClass.Warrior, HeroRarity.Purple) => new RarityProfile(1.7m, 14, 8, 0.03m, 2, 3m, 5m, 0.7m),
            // `divine` (золотой): B1026 = 2, ARM 15, MRES 9, DODGE 0.03, HPREG 2, энергия 3/5/0.7.
            (HeroClass.Warrior, HeroRarity.Gold) => new RarityProfile(2m, 15, 9, 0.03m, 2, 3m, 5m, 0.7m),
            // Охотник, строка 6 `Базовый`: ATK 30, HP 152, ARM 5, MRES 0, DODGE 0.02, HPREG 0, энергия 4/4/0.4.
            (HeroClass.Hunter, HeroRarity.Green) => new RarityProfile(1m, 5, 0, 0.02m, 0, 4m, 4m, 0.4m),
            // `rare`: B514 = 1.35, ARM 6, MRES 2, DODGE 0.02, HPREG 5; энергия остаётся из строки 6 (4/4/0.4),
            // потому что баннер `rare` ячеек `N/O/P` не содержит (HERO-STATS-SPEC §14 п. 4).
            (HeroClass.Hunter, HeroRarity.Blue) => new RarityProfile(1.35m, 6, 2, 0.02m, 5, 4m, 4m, 0.4m),
            // `mythical`: B770 = 1.7, ARM 8, MRES 3, DODGE 0.02, HPREG 10, энергия N770/O770/P770 = 3/5/0.7.
            (HeroClass.Hunter, HeroRarity.Purple) => new RarityProfile(1.7m, 8, 3, 0.02m, 10, 3m, 5m, 0.7m),
            // `divine` (золотой): B1026 = 2, ARM 10, MRES 3, DODGE 0.02, HPREG 15, энергия N1026/O1026/P1026 = 3/5/0.7.
            (HeroClass.Hunter, HeroRarity.Gold) => new RarityProfile(2m, 10, 3, 0.02m, 15, 3m, 5m, 0.7m),
            // Чародей: E6:P6; rare banner514, mythical770, divine1026.
            (HeroClass.Sorcerer, HeroRarity.Green) => new RarityProfile(1m, 3, 10, 0.02m, 3, 5m, 2m, 0.3m),
            (HeroClass.Sorcerer, HeroRarity.Blue) => new RarityProfile(1.35m, 5, 15, 0.02m, 5, 5m, 2m, 0.3m),
            (HeroClass.Sorcerer, HeroRarity.Purple) => new RarityProfile(1.7m, 8, 20, 0.02m, 10, 3m, 5m, 0.7m),
            (HeroClass.Sorcerer, HeroRarity.Gold) => new RarityProfile(2m, 10, 20, 0.02m, 15, 3m, 5m, 0.7m),
            // Целитель: E6:P6 and rarity banners. Owner confirmed Green HPREG=1 on2026-10-31 (M2=1 vs M258=3).
            (HeroClass.Healer, HeroRarity.Green) => new RarityProfile(1m, 13, 13, 0.02m, 1, 7m, 2m, 0.5m),
            (HeroClass.Healer, HeroRarity.Blue) => new RarityProfile(1.35m, 13, 15, 0.02m, 5, 7m, 2m, 0.5m),
            (HeroClass.Healer, HeroRarity.Purple) => new RarityProfile(1.7m, 13, 17, 0.02m, 5, 7m, 2m, 0.5m),
            (HeroClass.Healer, HeroRarity.Gold) => new RarityProfile(2m, 13, 20, 0.02m, 7, 7m, 2m, 0.5m),
            _ => throw new ArgumentOutOfRangeException(nameof(rarity), rarity, "Неизвестная редкость героя."),
        };

        private static void EnsureLevel(int level)
        {
            if (level < MinLevel || level > MaxLevel)
                throw new ArgumentOutOfRangeException(
                    nameof(level), level, $"Уровень героя должен быть в диапазоне {MinLevel}…{MaxLevel}.");
        }

        private static void EnsureStars(int stars)
        {
            if (stars < MinStars || stars > MaxStars)
                throw new ArgumentOutOfRangeException(
                    nameof(stars), stars, $"Число звёзд должно быть в диапазоне {MinStars}…{MaxStars}.");
        }
    }
}
