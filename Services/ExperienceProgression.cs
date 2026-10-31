using System;

namespace AncientServer.Services
{
    /// <summary>
    /// Результат начисления опыта игроку. Содержит только числа: ни сущностей,
    /// ни контекста БД, поэтому значение можно посчитать и сравнить без базы.
    /// </summary>
    /// <param name="Level">Уровень после начисления.</param>
    /// <param name="Experience">Остаток опыта внутри текущего уровня (то, что хранится в Player.Experience).</param>
    /// <param name="LevelsGained">Сколько уровней получено за это начисление (0 — ни одного).</param>
    /// <param name="ExperienceToNextLevel">Порог перехода с нового уровня на следующий.</param>
    public readonly record struct ExperienceGain(
        int Level,
        int Experience,
        int LevelsGained,
        long ExperienceToNextLevel);

    /// <summary>
    /// Опыт игрока и пороги уровней (задача S05). Чистый расчёт: не читает и не пишет БД,
    /// не зависит от времени, случайности и конфигурации.
    ///
    /// Кривая оставлена действующей серверной: порог перехода с уровня n на n+1 равен
    /// BaseThreshold + ThresholdStep * (n - 1), то есть 100, 150, 200, 250, ...
    /// Новое правило баланса не подтверждено материалами (S04: ai-memory/EXPERIENCE-SOURCES.md,
    /// «Правил опыта игрока в материалах нет»), поэтому кривая не меняется.
    ///
    /// Расчёт больших наград не циклится по уровням: число полученных уровней ищется бинарным
    /// поиском по сумме порогов (не более ~27 шагов для int-величин), промежуточные суммы
    /// считаются в Int128, поэтому переполнение int невозможно.
    /// </summary>
    public static class ExperienceProgression
    {
        /// <summary>Опыт, нужный для перехода с 1-го уровня на 2-й.</summary>
        public const int BaseThreshold = 100;

        /// <summary>Прирост порога за каждый следующий уровень.</summary>
        public const int ThresholdStep = 50;

        /// <summary>
        /// Порог перехода с <paramref name="level"/> на следующий уровень.
        /// Возвращается long: для больших уровней порог не помещается в int и не должен незаметно переполняться.
        /// </summary>
        public static long ExperienceToNextLevel(int level)
        {
            EnsureLevel(level);
            return BaseThreshold + (long)ThresholdStep * (level - 1);
        }

        /// <summary>
        /// Суммарный опыт, нужный для перехода с уровня <paramref name="level"/> на
        /// <paramref name="levels"/> уровней вперёд. Сумма арифметической прогрессии порогов,
        /// в Int128, чтобы не зависеть от величины уровня.
        /// </summary>
        public static Int128 RequiredExperience(int level, int levels)
        {
            EnsureLevel(level);
            if (levels < 0)
                throw new ArgumentOutOfRangeException(nameof(levels), levels, "Число уровней не может быть отрицательным.");

            // Пороги: BaseThreshold + ThresholdStep * (level - 1 + i), i = 0..levels-1.
            Int128 count = levels;
            Int128 first = (Int128)level - 1;
            Int128 last = (Int128)level + levels - 2;
            Int128 stepSum = count * (first + last) / 2;

            return (Int128)BaseThreshold * levels + (Int128)ThresholdStep * stepSum;
        }

        /// <summary>
        /// Начислить опыт и пересчитать уровень. Ничего не сохраняет: вызывающий код
        /// сам переносит <see cref="ExperienceGain.Level"/> и <see cref="ExperienceGain.Experience"/> в игрока.
        /// </summary>
        /// <param name="level">Текущий уровень игрока, не меньше 1.</param>
        /// <param name="experience">Текущий остаток опыта внутри уровня, не меньше 0.</param>
        /// <param name="reward">Начисляемый опыт, не меньше 0.</param>
        /// <exception cref="ArgumentOutOfRangeException">Уровень меньше 1, опыт или награда отрицательны.</exception>
        /// <exception cref="OverflowException">
        /// Остаток опыта не помещается в int и не может быть записан в Player.Experience без потери.
        /// </exception>
        public static ExperienceGain GrantExperience(int level, int experience, int reward)
        {
            EnsureLevel(level);
            EnsureNonNegative(experience, nameof(experience));
            EnsureNonNegative(reward, nameof(reward));

            // int + int в long: сумма не больше 2 * int.MaxValue, переполнения нет.
            long totalExperience = (long)experience + reward;

            int levelsGained = CountLevelsGained(level, totalExperience);
            long spent = (long)RequiredExperience(level, levelsGained);
            long remainder = totalExperience - spent;

            if (remainder > int.MaxValue)
                throw new OverflowException(
                    $"Остаток опыта {remainder} не помещается в int (уровень {level}, опыт {experience}, награда {reward}).");

            int newLevel = checked((int)((long)level + levelsGained));

            return new ExperienceGain(
                Level: newLevel,
                Experience: (int)remainder,
                LevelsGained: levelsGained,
                ExperienceToNextLevel: ExperienceToNextLevel(newLevel));
        }

        /// <summary>
        /// Наибольшее число уровней, которое можно получить за <paramref name="totalExperience"/>,
        /// начиная с уровня <paramref name="level"/>. Бинарный поиск: сложность O(log опыта),
        /// а не O(уровней), поэтому награда размером int.MaxValue считается за ~27 шагов.
        /// </summary>
        private static int CountLevelsGained(int level, long totalExperience)
        {
            // Каждый уровень стоит не меньше BaseThreshold, поэтому верхняя граница известна заранее.
            long upperBound = totalExperience / BaseThreshold;
            int high = upperBound > int.MaxValue ? int.MaxValue : (int)upperBound;
            int low = 0;

            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (RequiredExperience(level, middle) <= totalExperience)
                    low = middle;
                else
                    high = middle - 1;
            }

            return low;
        }

        private static void EnsureLevel(int level)
        {
            if (level < 1)
                throw new ArgumentOutOfRangeException(nameof(level), level, "Уровень не может быть меньше 1.");
        }

        private static void EnsureNonNegative(int value, string parameterName)
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(parameterName, value, "Отрицательные значения не начисляются.");
        }
    }
}
