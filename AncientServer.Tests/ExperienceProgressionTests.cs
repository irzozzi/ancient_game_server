using System.Reflection;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// Чистый расчёт прогрессии (задача S05): пороги 100 + 50*(level-1), начисление опыта
/// без циклов по уровням. Тесты работают только с числами: ни контекста БД, ни контроллеров,
/// поэтому база (в том числе рабочая) не затрагивается.
/// </summary>
public class ExperienceProgressionTests
{
    // ---------- Граница уровня ----------

    [Theory]
    [InlineData(1, 0, 99, 1, 99, 0)]
    [InlineData(1, 0, 100, 2, 0, 1)]
    [InlineData(1, 0, 101, 2, 1, 1)]
    [InlineData(1, 99, 1, 2, 0, 1)]
    [InlineData(2, 0, 149, 2, 149, 0)]
    [InlineData(2, 0, 150, 3, 0, 1)]
    [InlineData(2, 149, 1, 3, 0, 1)]
    [InlineData(5, 0, 299, 5, 299, 0)]
    [InlineData(5, 0, 300, 6, 0, 1)]
    [InlineData(10, 0, 0, 10, 0, 0)]
    public void GrantExperience_OnLevelBoundary_ChangesLevelOnlyAtThreshold(
        int level, int experience, int reward,
        int expectedLevel, int expectedExperience, int expectedLevelsGained)
    {
        var result = ExperienceProgression.GrantExperience(level, experience, reward);

        Assert.Equal(expectedLevel, result.Level);
        Assert.Equal(expectedExperience, result.Experience);
        Assert.Equal(expectedLevelsGained, result.LevelsGained);
        Assert.Equal(ExperienceProgression.ExperienceToNextLevel(expectedLevel), result.ExperienceToNextLevel);
    }

    // ---------- Несколько уровней за одно начисление ----------

    [Theory]
    [InlineData(1, 0, 249, 2, 149, 1)]   // 249 = 100 + остаток 149, до 150 не хватает
    [InlineData(1, 0, 250, 3, 0, 2)]     // 100 + 150 ровно
    [InlineData(1, 0, 450, 4, 0, 3)]     // 100 + 150 + 200 ровно
    [InlineData(1, 0, 600, 4, 150, 3)]   // 450 + 150, до 250 не хватает
    [InlineData(1, 0, 700, 5, 0, 4)]     // 100 + 150 + 200 + 250 ровно
    [InlineData(3, 10, 500, 5, 60, 2)]   // 200 + 250 = 450, остаток 60
    public void GrantExperience_WithMultipleLevels_KeepsRemainder(
        int level, int experience, int reward,
        int expectedLevel, int expectedExperience, int expectedLevelsGained)
    {
        var result = ExperienceProgression.GrantExperience(level, experience, reward);

        Assert.Equal(expectedLevel, result.Level);
        Assert.Equal(expectedExperience, result.Experience);
        Assert.Equal(expectedLevelsGained, result.LevelsGained);
        Assert.True(result.Experience < result.ExperienceToNextLevel);
    }

    // ---------- Остаток и нулевая награда ----------

    [Theory]
    [InlineData(1, 0, 251, 3, 1)]
    [InlineData(7, 25, 100, 7, 125)]
    [InlineData(4, 349, 1, 5, 100)]      // порог 4-го уровня 250: 350 - 250 = 100, до 300 не хватает
    public void GrantExperience_CarriesRemainderIntoNextLevel(
        int level, int experience, int reward, int expectedLevel, int expectedExperience)
    {
        var result = ExperienceProgression.GrantExperience(level, experience, reward);

        Assert.Equal(expectedLevel, result.Level);
        Assert.Equal(expectedExperience, result.Experience);
        Assert.Equal(expectedLevel, level + result.LevelsGained);
    }

    [Fact]
    public void GrantExperience_WithZeroReward_ReturnsSameState()
    {
        var result = ExperienceProgression.GrantExperience(12, 425, 0);

        Assert.Equal(12, result.Level);
        Assert.Equal(425, result.Experience);
        Assert.Equal(0, result.LevelsGained);
        Assert.Equal(650, result.ExperienceToNextLevel); // 100 + 50 * 11
    }

    // ---------- Формула порогов и суммы порогов ----------

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 150)]
    [InlineData(3, 200)]
    [InlineData(4, 250)]
    [InlineData(10, 550)]
    [InlineData(100, 5050)]
    public void ExperienceToNextLevel_FollowsConfirmedServerCurve(int level, long expected)
    {
        Assert.Equal(expected, ExperienceProgression.ExperienceToNextLevel(level));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, 100)]
    [InlineData(1, 2, 250)]
    [InlineData(1, 3, 450)]
    [InlineData(5, 1, 300)]
    [InlineData(5, 3, 1050)]     // 300 + 350 + 400
    public void RequiredExperience_SumsThresholdsOfLevels(int level, int levels, long expected)
    {
        Assert.Equal((Int128)expected, ExperienceProgression.RequiredExperience(level, levels));
    }

    // ---------- Совпадение с прежним циклом контроллеров ----------

    [Fact]
    public void GrantExperience_MatchesLegacyLevelUpLoop()
    {
        int[] experiences = { 0, 37, 99, 100, 149, 250, 1000 };
        int[] rewards = { 0, 1, 49, 50, 99, 100, 101, 150, 250, 999, 5000, 50_000 };

        for (var level = 1; level <= 30; level++)
        {
            foreach (var experience in experiences)
            {
                foreach (var reward in rewards)
                {
                    var expected = LegacyLoop(level, experience, reward);
                    var actual = ExperienceProgression.GrantExperience(level, experience, reward);

                    Assert.Equal(expected.Level, actual.Level);
                    Assert.Equal(expected.Experience, actual.Experience);
                    Assert.Equal(expected.LevelsGained, actual.LevelsGained);
                }
            }
        }
    }

    /// <summary>
    /// Прежний код контроллеров (GameController/DungeonController/PromoController):
    /// цикл `while (Experience >= expToNext)`. Считает в long, чтобы сравнение не ломалось
    /// о переполнение, но повторяет прежнее правило шаг за шагом.
    /// </summary>
    private static (int Level, int Experience, int LevelsGained) LegacyLoop(int level, int experience, int reward)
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

    [Theory]
    [InlineData(1, 0, int.MaxValue)]
    [InlineData(1, int.MaxValue, int.MaxValue)]
    [InlineData(9000, 120, 1_000_000)]
    public void GrantExperience_WithHugeReward_MatchesLegacyLoop(int level, int experience, int reward)
    {
        var expected = LegacyLoop(level, experience, reward);
        var actual = ExperienceProgression.GrantExperience(level, experience, reward);

        Assert.Equal(expected.Level, actual.Level);
        Assert.Equal(expected.Experience, actual.Experience);
        Assert.Equal(expected.LevelsGained, actual.LevelsGained);
    }

    // ---------- Отрицательный ввод ----------

    [Fact]
    public void GrantExperience_WithZeroLevel_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => ExperienceProgression.GrantExperience(0, 0, 100));

        Assert.Equal("level", exception.ParamName);
    }

    [Fact]
    public void GrantExperience_WithNegativeExperience_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => ExperienceProgression.GrantExperience(1, -1, 100));

        Assert.Equal("experience", exception.ParamName);
    }

    [Fact]
    public void GrantExperience_WithNegativeReward_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => ExperienceProgression.GrantExperience(1, 0, -1));

        Assert.Equal("reward", exception.ParamName);
    }

    [Fact]
    public void ThresholdHelpers_WithNegativeInput_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ExperienceProgression.ExperienceToNextLevel(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExperienceProgression.ExperienceToNextLevel(-5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExperienceProgression.RequiredExperience(1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExperienceProgression.RequiredExperience(0, 1));
    }

    // ---------- Переполнение ----------

    [Fact]
    public void ExperienceToNextLevel_WithMaxLevel_DoesNotOverflowInt()
    {
        // 100 + 50 * (int.MaxValue - 1) = 107 374 182 400 — больше int, поэтому результат long.
        Assert.Equal(107_374_182_400L, ExperienceProgression.ExperienceToNextLevel(int.MaxValue));
    }

    [Fact]
    public void GrantExperience_WithMaxRewards_DoesNotWrapAndConservesExperience()
    {
        var result = ExperienceProgression.GrantExperience(1, int.MaxValue, int.MaxValue);

        long total = 2L * int.MaxValue;
        long spent = (long)ExperienceProgression.RequiredExperience(1, result.LevelsGained);

        Assert.True(result.LevelsGained > 0);
        Assert.InRange(result.Experience, 0, int.MaxValue);
        Assert.Equal(total, spent + result.Experience);
        Assert.True(result.Experience < result.ExperienceToNextLevel);
        Assert.Equal(1 + result.LevelsGained, result.Level);
    }

    [Fact]
    public void GrantExperience_AtHugeLevel_KeepsExperienceWithoutLevelUp()
    {
        var result = ExperienceProgression.GrantExperience(int.MaxValue, 0, 1_000_000);

        Assert.Equal(int.MaxValue, result.Level);
        Assert.Equal(1_000_000, result.Experience);
        Assert.Equal(0, result.LevelsGained);
        Assert.Equal(107_374_182_400L, result.ExperienceToNextLevel);
    }

    [Fact]
    public void GrantExperience_WhenRemainderDoesNotFitInt_ThrowsOverflow()
    {
        // На уровне 86 000 000 порог равен 4 300 000 050 — больше суммы двух int.MaxValue,
        // поэтому опыт не тратится, а остаток 4 294 967 294 в Player.Experience (int) не помещается.
        Assert.Throws<OverflowException>(
            () => ExperienceProgression.GrantExperience(86_000_000, int.MaxValue, int.MaxValue));
    }

    // ---------- Чистота расчёта: без БД и без состояния ----------

    [Fact]
    public void Progression_IsStatelessAndDoesNotTouchDatabase()
    {
        var type = typeof(ExperienceProgression);

        Assert.True(type.IsAbstract && type.IsSealed, "ExperienceProgression должен быть статическим классом");
        Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.True(typeof(ExperienceGain).IsValueType, "ExperienceGain должен быть значимым типом без ссылок на сущности");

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
}
