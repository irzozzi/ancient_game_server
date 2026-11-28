using AncientServer.Models;

namespace AncientServer.Services
{
    /// <summary>
    /// H04: стабильные коды ошибок развития героя (тот же приём, что у
    /// <see cref="PlayerHeroErrorCodes"/> и <see cref="CityContentErrorCodes"/>).
    /// </summary>
    internal static class HeroLevelUpErrorCodes
    {
        /// <summary>Ожидаемый уровень не передан или меньше 1 — повтор запроса не отличить от нового.</summary>
        public const string ExpectedLevelInvalid = "EXPECTED_LEVEL_INVALID";

        /// <summary>Уровень героя уже не тот, что ожидал запрос (повтор или параллельный запрос).</summary>
        public const string LevelMismatch = "LEVEL_MISMATCH";

        /// <summary>Цена недоступна для неизвестной версии шаблона.</summary>
        public const string LevelCostUnresolved = "LEVEL_COST_UNRESOLVED";

        /// <summary>Осколков, значков или фрагментов меньше, чем стоит шаг.</summary>
        public const string InsufficientResources = "INSUFFICIENT_RESOURCES";
    }

    /// <summary>H04: исход одной операции повышения уровня.</summary>
    internal enum HeroLevelUpStatus
    {
        Success,
        PlayerNotFound,
        HeroNotFound,
        ExpectedLevelInvalid,
        LevelMismatch,
        CostUnresolved,
        BattleActive,
        MaxLevelReached,
        EstateLevelRequired,
        InsufficientResources
    }

    /// <summary>
    /// H04: результат повышения уровня. Содержит сущность только при успехе; при отказе
    /// изменения не сохраняются, поэтому вызывающему коду не нужно откатывать данные.
    /// </summary>
    internal sealed class HeroLevelUpResult
    {
        private HeroLevelUpResult(
            HeroLevelUpStatus status,
            PlayerHero? hero = null,
            HeroLevelCost? cost = null,
            int? currentLevel = null,
            int? availableShards = null,
            int? availableBadges = null, int? availableFragments = null, string shardKind = "ordinary")
        {
            Status = status;
            ShardKind = shardKind;
            Hero = hero;
            Cost = cost;
            CurrentLevel = currentLevel;
            AvailableShards = availableShards;
            AvailableBadges = availableBadges;
            AvailableFragments = availableFragments;
        }

        public HeroLevelUpStatus Status { get; }
        public string ShardKind { get; }

        /// <summary>Экземпляр после успешного шага; null при любом отказе.</summary>
        public PlayerHero? Hero { get; }

        /// <summary>Списанная цена; null, если шаг не состоялся.</summary>
        public HeroLevelCost? Cost { get; }

        /// <summary>Фактический уровень при <see cref="HeroLevelUpStatus.LevelMismatch"/>.</summary>
        public int? CurrentLevel { get; }

        /// <summary>Баланс осколков нужного тира при нехватке ресурсов.</summary>
        public int? AvailableShards { get; }

        /// <summary>Баланс значков при нехватке ресурсов.</summary>
        public int? AvailableBadges { get; }
        public int? AvailableFragments { get; }

        public static HeroLevelUpResult Succeeded(PlayerHero hero, HeroLevelCost cost, string shardKind = "ordinary") =>
            new(HeroLevelUpStatus.Success, hero, cost, shardKind: shardKind);

        public static HeroLevelUpResult PlayerMissing() => new(HeroLevelUpStatus.PlayerNotFound);

        public static HeroLevelUpResult HeroNotFound() => new(HeroLevelUpStatus.HeroNotFound);

        public static HeroLevelUpResult InvalidExpectedLevel() => new(HeroLevelUpStatus.ExpectedLevelInvalid);

        public static HeroLevelUpResult Mismatch(int currentLevel) =>
            new(HeroLevelUpStatus.LevelMismatch, currentLevel: currentLevel);

        public static HeroLevelUpResult EstateLevelRequired(int limit) => new(HeroLevelUpStatus.EstateLevelRequired, currentLevel: limit);

        public static HeroLevelUpResult MaxLevelReached() => new(HeroLevelUpStatus.MaxLevelReached);

        public static HeroLevelUpResult BattleActive() => new(HeroLevelUpStatus.BattleActive);

        public static HeroLevelUpResult CostUnresolved() => new(HeroLevelUpStatus.CostUnresolved);

        public static HeroLevelUpResult Insufficient(HeroLevelCost cost, int availableShards, int availableBadges, int availableFragments = 0, string shardKind = "ordinary") =>
            new(HeroLevelUpStatus.InsufficientResources,
                cost: cost,
                currentLevel: null,
                availableShards: availableShards,
                availableBadges: availableBadges, availableFragments: availableFragments, shardKind: shardKind);
    }
}
