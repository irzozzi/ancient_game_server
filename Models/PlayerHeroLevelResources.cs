namespace AncientServer.Models
{
    /// <summary>
    /// H04: ресурсы игрока, которыми оплачивается развитие героев.
    ///
    /// Источник чисел — `стройка_ресурсы_производство_05_июля_26.xlsx`, лист
    /// `Рост персонажа и звезд`: колонка B «Кол-во осколков», колонка C «Кол-во значков»
    /// (строки 4–222 = целевые уровни героя 2–220). Осколки различаются по тирам 1–6 —
    /// сводка того же листа G25:L54 («осколки 1 ур» … «осколки 6 ур»).
    ///
    /// Это не опыт: уровень героя оплачивается ресурсами, `Player.Experience` к нему не
    /// применяется (HERO-OWNERSHIP §6.1, ловушка 10). Отдельная таблица, а не колонки
    /// `Players`, чтобы не менять форму профиля игрока и существующие строки; связь
    /// один-к-одному по <see cref="PlayerId"/>. Выдача и производство ресурсов не входят
    /// в H04: балансы начинаются с нуля и не подменяются догадкой.
    /// </summary>
    public class PlayerHeroLevelResources
    {
        /// <summary>Владелец кошелька: <see cref="Player.Id"/>; он же первичный ключ.</summary>
        public string PlayerId { get; set; } = string.Empty;

        /// <summary>Осколки тира 1 (уровни героя 2–20 по сводке книги).</summary>
        public int ShardsTier1 { get; set; }

        /// <summary>Осколки тира 2 (уровни 21–40).</summary>
        public int ShardsTier2 { get; set; }

        /// <summary>Осколки тира 3 (уровни 41–60).</summary>
        public int ShardsTier3 { get; set; }

        /// <summary>Осколки тира 4 (уровни 61–80).</summary>
        public int ShardsTier4 { get; set; }

        /// <summary>Осколки тира 5 (уровни 81–150 в книге; H04 расходует до 100).</summary>
        public int ShardsTier5 { get; set; }

        /// <summary>Осколки тира 6 (уровни 151–220 в книге; H04 их пока не расходует).</summary>
        public int ShardsTier6 { get; set; }

        /// <summary>Значки — вторая часть цены уровня (колонка C книги).</summary>
        public int Badges { get; set; }
    }
}
