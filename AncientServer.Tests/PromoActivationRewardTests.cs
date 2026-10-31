using System.Reflection;
using AncientServer.Controllers;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// Награда промокода (задача S08). До любых изменений состояния проверяется
/// неотрицательность всех трёх наград, а опыт считается через ExperienceProgression.
/// Сам Activate первым делом читает PostgreSQL, а тестовый контур намеренно смотрит
/// в недоступный порт, поэтому здесь вызывается тот же чистый расчёт CalculateReward,
/// который Activate выполняет ДО мутации игрока и промокода: если он вернул ошибку,
/// значит ни баланс, ни использование промокода не изменились.
/// Вызов приватного метода через рефлексию — тот же приём, что в тестах S01/S05;
/// публичная поверхность сборки сервера ради тестов не расширяется.
/// </summary>
public class PromoActivationRewardTests
{
    [Theory]
    [InlineData(-1, 0, 0, "платина")]
    [InlineData(0, -1, 0, "духовная энергия")]
    [InlineData(0, 0, -1, "опыт")]
    public void CalculateReward_WithNegativeReward_ReturnsErrorAndKeepsState(
        int platinumReward, int spiritReward, int experienceReward, string expectedField)
    {
        var player = new Player
        {
            Id = "player1",
            Level = 5,
            Experience = 70,
            Platinum = 400,
            SpiritEnergy = 12
        };

        var promo = new PromoCode
        {
            Id = "promo1",
            Code = "TEST",
            RewardPlatinum = platinumReward,
            RewardSpiritEnergy = spiritReward,
            RewardExperience = experienceReward,
            CurrentUses = 0
        };

        var playerBefore = (player.Level, player.Experience, player.Platinum, player.SpiritEnergy);

        var (gain, error) = CalculateReward(player, promo);

        Assert.Null(gain);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Contains(expectedField, error!);

        // Ни игрок, ни промокод не изменены: использование не списано, баланс прежний.
        Assert.Equal(playerBefore, (player.Level, player.Experience, player.Platinum, player.SpiritEnergy));
        Assert.Equal(0, promo.CurrentUses);
        Assert.Empty(promo.UsedByPlayerIds);
        Assert.Equal(
            (platinumReward, spiritReward, experienceReward),
            (promo.RewardPlatinum, promo.RewardSpiritEnergy, promo.RewardExperience));
    }

    [Theory]
    [InlineData(0, 0, 0, "Некорректные данные прогрессии игрока")]              // уровень меньше 1
    [InlineData(1, -1, 0, "Некорректные данные прогрессии игрока")]             // отрицательный остаток
    [InlineData(86_000_000, int.MaxValue, 1, "Слишком большая награда опыта")]  // остаток не влезает в int
    public void CalculateReward_WithInvalidPlayerProgress_ReturnsError(
        int level, int experience, int experienceReward, string expectedError)
    {
        var player = new Player
        {
            Id = "player1",
            Level = level,
            Experience = experience,
            Platinum = 400,
            SpiritEnergy = 12
        };

        var promo = new PromoCode
        {
            Id = "promo1",
            Code = "TEST",
            RewardPlatinum = 10,
            RewardSpiritEnergy = 5,
            RewardExperience = experienceReward
        };

        var playerBefore = (player.Level, player.Experience, player.Platinum, player.SpiritEnergy);

        var (gain, error) = CalculateReward(player, promo);

        Assert.Null(gain);
        Assert.Equal(expectedError, error);
        Assert.Equal(playerBefore, (player.Level, player.Experience, player.Platinum, player.SpiritEnergy));
        Assert.Equal(0, promo.CurrentUses);
        Assert.Empty(promo.UsedByPlayerIds);
    }

    [Fact]
    public void CalculateReward_ForValidReward_MatchesLegacyActivation()
    {
        int[] experiences = { 0, 37, 99, 149, 250, 1000 };
        int[] rewards = { 0, 1, 49, 100, 150, 250, 999, 5000 };

        for (var level = 1; level <= 30; level++)
        {
            foreach (var experience in experiences)
            {
                foreach (var reward in rewards)
                {
                    var player = new Player
                    {
                        Id = "player1",
                        Level = level,
                        Experience = experience,
                        Platinum = 400,
                        SpiritEnergy = 12
                    };

                    var promo = new PromoCode
                    {
                        Id = "promo1",
                        Code = "TEST",
                        RewardPlatinum = 25,
                        RewardSpiritEnergy = 5,
                        RewardExperience = reward
                    };

                    var (gain, error) = CalculateReward(player, promo);

                    Assert.Null(error);
                    Assert.NotNull(gain);

                    var legacy = LegacyActivation(level, experience, reward);

                    // Поля ответа Activate: newLevel и levelsGained.
                    Assert.Equal(legacy.Level, gain!.Value.Level);
                    Assert.Equal(legacy.LevelsGained, gain!.Value.LevelsGained);

                    // Player.Experience после начисления — остаток внутри уровня.
                    Assert.Equal(legacy.Experience, gain!.Value.Experience);

                    // Расчёт ничего не меняет: начисление делает Activate после успешной проверки.
                    Assert.Equal(level, player.Level);
                    Assert.Equal(experience, player.Experience);
                    Assert.Equal(400, player.Platinum);
                    Assert.Equal(12, player.SpiritEnergy);
                    Assert.Equal(0, promo.CurrentUses);
                    Assert.Empty(promo.UsedByPlayerIds);
                }
            }
        }
    }

    [Fact]
    public void CalculateReward_WithAllZeroRewards_IsAllowedAndChangesNothing()
    {
        var player = new Player { Id = "player1", Level = 7, Experience = 20, Platinum = 1, SpiritEnergy = 2 };
        var promo = new PromoCode { Id = "promo1", Code = "ZERO" };

        var (gain, error) = CalculateReward(player, promo);

        Assert.Null(error);
        Assert.NotNull(gain);
        Assert.Equal(7, gain!.Value.Level);
        Assert.Equal(20, gain!.Value.Experience);
        Assert.Equal(0, gain!.Value.LevelsGained);
        Assert.Equal(7, player.Level);
        Assert.Equal(20, player.Experience);
        Assert.Equal(1, player.Platinum);
        Assert.Equal(2, player.SpiritEnergy);
    }

    /// <summary>
    /// Вызов PromoController.CalculateReward. Метод приватный, потому что снаружи
    /// контроллера он не нужен; тест проверяет ровно тот код, который вызывает Activate.
    /// </summary>
    private static (ExperienceGain? Gain, string? Error) CalculateReward(Player player, PromoCode promo)
    {
        var method = typeof(PromoController).GetMethod(
            "CalculateReward",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);

        var result = method!.Invoke(null, new object[] { player, promo });

        Assert.NotNull(result);

        return ((ExperienceGain?, string?))result!;
    }

    /// <summary>
    /// Прежний код Activate: `player.Experience += reward`, затем `while` с пересчётом
    /// порога `100 + (level - 1) * 50` после каждого повышения уровня.
    /// </summary>
    private static (int Level, int Experience, int LevelsGained) LegacyActivation(
        int level, int experience, int reward)
    {
        long currentExperience = (long)experience + reward;
        var currentLevel = level;
        var levelsGained = 0;
        var expToNext = 100 + (currentLevel - 1) * 50L;

        while (currentExperience >= expToNext)
        {
            currentExperience -= expToNext;
            currentLevel++;
            levelsGained++;
            expToNext = 100 + (currentLevel - 1) * 50L;
        }

        return (currentLevel, (int)currentExperience, levelsGained);
    }
}
