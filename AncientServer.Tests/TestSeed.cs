using AncientServer.Data;
using AncientServer.Models;

namespace AncientServer.Tests;

/// <summary>
/// S12: детерминированные тестовые данные. Это не игровой баланс и не контент:
/// значения синтетические, идентификаторы начинаются с test-, чтобы их нельзя
/// было спутать с рабочими данными.
/// </summary>
internal static class TestSeed
{
    public const string PlayerId = "test-player-0001";
    public const string PlayerUsername = "test_player_0001";
    public const string PlayerPasswordHash = "TEST-ONLY-NOT-A-HASH";
    public const int PlayerPlatinum = 100;

    public const string ContinentName = "TEST-CONTINENT";
    public const string CityName = "TEST-CITY";
    public const string MineId = "test-mine-0001";
    public const string MobId = "test-mob-0001";
    public const string DungeonId = "test-dungeon-0001";
    public const string PromoCodeValue = "TEST-ONLY-PROMO";

    public static async Task SeedAsync(AncientGameContext context)
    {
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var continent = new Continent
        {
            Id = 1,
            Name = ContinentName,
            Element = "test",
            Description = "Synthetic test data (S12), not game content",
            CenterX = 0,
            CenterZ = 0,
            MaxPlayers = 1,
            CurrentPlayers = 0,
            IsAvailable = true,
            IsStarter = true,
            IsCentral = false,
            LevelRequirement = 1,
            BonusType = "none"
        };

        var city = new City
        {
            Id = 1,
            ContinentId = 1,
            Level = 1,
            CenterX = 0,
            CenterZ = 0,
            Name = CityName,
            Buff = "test",
            Settlements =
            {
                new PlayerSettlement { PlayerId = PlayerId, LocalX = 1, LocalZ = 2, Level = 1 }
            },
            Mines =
            {
                new Mine
                {
                    Id = MineId,
                    Type = "platinum",
                    LocalX = 3,
                    LocalZ = 4,
                    Amount = 10,
                    MaxAmount = 10
                }
            },
            MobCamps =
            {
                new MobCamp
                {
                    Id = MobId,
                    MobType = "test_mob",
                    Level = 1,
                    LocalX = 5,
                    LocalZ = 6,
                    IsAlive = true,
                    Health = 1,
                    MaxHealth = 1,
                    AttackPower = 1,
                    RewardExp = 1,
                    RewardMinPlatinum = 0,
                    RewardMaxPlatinum = 0
                }
            },
            Dungeons =
            {
                new Dungeon
                {
                    Id = DungeonId,
                    DungeonType = "test_dungeon",
                    Level = 1,
                    LocalX = 7,
                    LocalZ = 8,
                    LastCompletedTime = DateTime.MinValue,
                    CooldownHours = 1,
                    RewardExp = 1,
                    RewardMinPlatinum = 0,
                    RewardMaxPlatinum = 0,
                    RewardMinSpirit = 0,
                    RewardMaxSpirit = 0,
                    MinPlayerLevel = 1
                }
            }
        };

        var player = new Player
        {
            Id = PlayerId,
            Username = PlayerUsername,
            PasswordHash = PlayerPasswordHash,
            ContinentId = 1,
            CityId = 1,
            CreatedAt = createdAt,
            LastLogin = createdAt,
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = PlayerPlatinum,
            SpiritEnergy = 0,
            Language = "ru"
        };

        var promo = new PromoCode
        {
            Id = "test-promo-0001",
            Code = PromoCodeValue,
            Description = "Synthetic test data (S12), not a real promo code",
            RewardPlatinum = 0,
            RewardSpiritEnergy = 0,
            RewardExperience = 0,
            MaxUses = 1,
            CurrentUses = 0,
            IsActive = true,
            CreatedAt = createdAt,
            UsedByPlayerIds = new List<string>()
        };

        context.Continents.Add(continent);
        context.Cities.Add(city);
        context.Players.Add(player);
        context.PromoCodes.Add(promo);

        await context.SaveChangesAsync();
    }
}
