using System;

namespace AncientServer.Services
{
    /// <summary>
    /// Результат арифметики одного сбора шахты (задача S11). Содержит только числа:
    /// ни сущностей, ни контекста БД, поэтому значение можно посчитать и сравнить без базы.
    /// </summary>
    /// <param name="Requested">Сколько игрок запросил (GatherMineRequest.Amount), всегда больше 0.</param>
    /// <param name="RemainingBefore">Остаток шахты до операции.</param>
    /// <param name="Gathered">Фактически выданное количество: столько же вычитается из шахты.</param>
    /// <param name="RemainingAfter">Остаток шахты после операции, всегда 0..MaxAmount.</param>
    /// <param name="Respawned">Остаток стал нулевым, поэтому шахту нужно заменить новой.</param>
    public readonly record struct GatherOutcome(
        int Requested,
        int RemainingBefore,
        int Gathered,
        int RemainingAfter,
        bool Respawned);

    /// <summary>
    /// Добыча из шахты: остаток и награда (задача S11). Чистый расчёт — не читает и не пишет БД,
    /// не зависит от времени и случайности.
    ///
    /// Действующие правила сохранены как в серверном коде:
    /// бонус континента — это +10% к добыче платины (тип бонуса <c>defense</c>) и к добыче
    /// энергии духа (тип бонуса <c>speed</c>), проценты считаются с усечением.
    /// Материал «логика мира» §3.2 подтверждает только сами +10% для платины и духа
    /// (ai-memory/GATHERING-CONTRACT.md §2), поэтому новых процентов и правила округления
    /// здесь не вводится.
    ///
    /// Исправление S11 — инвариант остатка (BASELINE.md, GAME-004): выданное количество
    /// ограничивается остатком шахты, поэтому <c>0 &lt;= mine.Amount &lt;= MaxAmount</c> и
    /// <c>gathered &lt;= mine.Amount</c> выполняются всегда. Остаток уменьшается ровно на выданное,
    /// то есть шахта отдаёт не больше, чем в ней было. Как именно бонус соотносится с расходом
    /// шахты (вопрос Q1 контракта) владельцем ещё не утверждено — здесь сохранено текущее
    /// поведение сервера («бонус применяется до ограничения по остатку»).
    /// </summary>
    public static class MineGathering
    {
        /// <summary>Бонус добычи платины на континенте с типом бонуса <c>defense</c>, в процентах.</summary>
        public const int PlatinumBonusPercent = 10;

        /// <summary>Бонус добычи энергии духа на континенте с типом бонуса <c>speed</c>, в процентах.</summary>
        public const int SpiritBonusPercent = 10;

        /// <summary>
        /// Бонус к добыче в процентах для пары «тип шахты — тип бонуса континента».
        /// Соответствие <c>defense</c> → платина и <c>speed</c> → дух взято из текущего кода
        /// (<c>GameController.GatherMine</c>); расхождение самих названий с материалом описано
        /// в GATHERING-CONTRACT.md §3 и этой задачей не меняется.
        /// </summary>
        public static int BonusPercentFor(string? mineType, string? continentBonusType)
        {
            if (continentBonusType == "defense" && mineType == "platinum")
                return PlatinumBonusPercent;
            if (continentBonusType == "speed" && mineType == "spirit")
                return SpiritBonusPercent;
            return 0;
        }

        /// <summary>
        /// Награда с бонусом к добыче. Проценты считаются целочисленно с усечением, как прежде
        /// (<c>(int)(amount * 1.1f)</c>), но в long: значение больше <see cref="int.MaxValue"/>
        /// не превращается в отрицательное число, а ограничивается максимумом int.
        /// </summary>
        /// <param name="amount">Добытое количество, не меньше 0.</param>
        /// <param name="bonusPercent">Бонус в процентах, не меньше 0.</param>
        public static int BonusAward(int amount, int bonusPercent)
        {
            if (amount < 0)
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "Добытое количество не может быть отрицательным.");
            if (bonusPercent < 0)
                throw new ArgumentOutOfRangeException(nameof(bonusPercent), bonusPercent, "Бонус не может быть отрицательным.");

            long awarded = (long)amount * (100L + bonusPercent) / 100L;
            return awarded > int.MaxValue ? int.MaxValue : (int)awarded;
        }

        /// <summary>
        /// Посчитать один сбор: сколько игрок получит, сколько останется в шахте и нужен ли респавн.
        /// Ничего не сохраняет: вызывающий код сам переносит <see cref="GatherOutcome.Gathered"/>
        /// в игрока, <see cref="GatherOutcome.RemainingAfter"/> в шахту и при
        /// <see cref="GatherOutcome.Respawned"/> заменяет шахту новой.
        /// </summary>
        /// <param name="requested">Запрошенное количество, не меньше 1 (граница проверяется в S09).</param>
        /// <param name="remaining">Остаток шахты до операции, не меньше 0.</param>
        /// <param name="maxAmount">Максимум шахты (Mine.MaxAmount), не меньше 0.</param>
        /// <param name="mineType">Тип шахты: <c>platinum</c> или <c>spirit</c>.</param>
        /// <param name="continentBonusType">Тип бонуса континента игрока или null.</param>
        /// <exception cref="ArgumentOutOfRangeException">Запрошено неположительное количество, отрицательный остаток или отрицательный максимум.</exception>
        public static GatherOutcome Apply(
            int requested,
            int remaining,
            int maxAmount,
            string? mineType,
            string? continentBonusType)
        {
            if (requested <= 0)
                throw new ArgumentOutOfRangeException(nameof(requested), requested, "Количество добычи должно быть положительным.");
            if (remaining < 0)
                throw new ArgumentOutOfRangeException(nameof(remaining), remaining, "Остаток шахты не может быть отрицательным.");
            if (maxAmount < 0)
                throw new ArgumentOutOfRangeException(nameof(maxAmount), maxAmount, "Максимум шахты не может быть отрицательным.");

            // Из пустой шахты взять нечего: сбор не даёт награды и не запускает респавн.
            if (remaining == 0)
                return new GatherOutcome(requested, 0, 0, 0, false);

            // Сколько игрок может взять из остатка.
            int taken = Math.Min(requested, remaining);

            // Бонус применяется до ограничения по остатку, поэтому добыча не превышает остаток
            // и шахта не уходит в минус (BASELINE.md, GAME-004: gathered <= mine.Amount).
            int gathered = Math.Min(BonusAward(taken, BonusPercentFor(mineType, continentBonusType)), remaining);

            // Остаток не может быть отрицательным или больше максимума, даже если сохранённые
            // данные уже были несогласованы (защита, а не переделка хранения).
            int remainingAfter = Math.Clamp(remaining - gathered, 0, maxAmount);

            return new GatherOutcome(
                Requested: requested,
                RemainingBefore: remaining,
                Gathered: gathered,
                RemainingAfter: remainingAfter,
                Respawned: remainingAfter == 0);
        }

        /// <summary>
        /// Начислить ресурс игроку без переполнения int: сумма больше <see cref="int.MaxValue"/>
        /// ограничивается максимумом int, поэтому баланс не станет отрицательным.
        /// </summary>
        /// <param name="current">Текущее значение ресурса у игрока.</param>
        /// <param name="delta">Начисляемое количество, не меньше 0.</param>
        public static int AddClamped(int current, int delta)
        {
            if (delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta), delta, "Начисляемое количество не может быть отрицательным.");

            long sum = (long)current + delta;
            return sum > int.MaxValue ? int.MaxValue : (int)sum;
        }
    }
}
