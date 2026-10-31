using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// Контракт ответа EnterDungeon (задача S07): в reward отдаются newLevel, levelsGained,
/// currentExperience и experienceToNextLevel. Порог в ответе — это порог НОВОГО уровня,
/// как и в прежнем цикле подземелья; служба прогрессии должна давать те же четыре числа.
/// Тест чистый и в БД не ходит: сам EnterDungeon читает PostgreSQL, а здесь проверяется
/// ровно та часть, которую он теперь берёт из ExperienceProgression.
/// </summary>
public class DungeonProgressionContractTests
{
    [Fact]
    public void GrantExperience_MatchesDungeonResponseFields_AndLegacyThreshold()
    {
        int[] experiences = { 0, 37, 99, 149, 250, 1000 };
        int[] rewards = { 0, 1, 49, 100, 150, 250, 999, 5000 };

        for (var level = 1; level <= 30; level++)
        {
            foreach (var experience in experiences)
            {
                foreach (var reward in rewards)
                {
                    var legacy = LegacyLoop(level, experience, reward);
                    var gain = ExperienceProgression.GrantExperience(level, experience, reward);

                    Assert.Equal(legacy.Level, gain.Level);                       // newLevel
                    Assert.Equal(legacy.Experience, gain.Experience);             // currentExperience
                    Assert.Equal(legacy.LevelsGained, gain.LevelsGained);         // levelsGained
                    Assert.Equal(legacy.ExperienceToNextLevel, gain.ExperienceToNextLevel);
                }
            }
        }
    }

    [Fact]
    public void ExperienceToNextLevel_IsAlwaysComputedForTheNewLevel()
    {
        for (var level = 1; level <= 100; level++)
        {
            var gain = ExperienceProgression.GrantExperience(level, 0, 0);

            Assert.Equal(level, gain.Level);
            Assert.Equal(ExperienceProgression.ExperienceToNextLevel(level), gain.ExperienceToNextLevel);
        }
    }

    /// <summary>
    /// Прежний код EnterDungeon: `player.Experience += expReward`, затем
    /// `while (player.Experience >= expToNext)` с пересчётом порога после каждого уровня.
    /// После цикла expToNext — порог нового уровня, именно он уходил в experienceToNextLevel.
    /// </summary>
    private static (int Level, int Experience, int LevelsGained, long ExperienceToNextLevel) LegacyLoop(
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

        return (currentLevel, (int)currentExperience, levelsGained, expToNext);
    }
}
