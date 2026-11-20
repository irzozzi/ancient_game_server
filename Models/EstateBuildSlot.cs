using System;

namespace AncientServer.Models
{
    /// <summary>
    /// E02-02: единственный общий строительный слот поместья
    /// (SERVER-TIME-AND-COMMANDS.md §8.4: «Один общий строительный слот на поместье»;
    /// §12.2 — минимальные сущности E02-02).
    ///
    /// Ключ — <see cref="EstateId"/>: вторая строка для того же поместья невозможна на уровне БД,
    /// поэтому «общий слот один» — факт схемы, а не договорённость кода. Комнаты в этот слот
    /// не входят: они занимают свои слоты (<see cref="Room.SlotId"/>), а стройка — общий.
    ///
    /// Здесь намеренно нет статуса, времени готовности, целевого уровня и снимка цены: по
    /// SERVER-TIME-AND-COMMANDS.md §6.1 и §12.2 это состояние операции, его добавит E03
    /// (<c>Operations</c>, <c>Kind='build'</c>) вместе с частичным уникальным индексом
    /// <c>UNIQUE(EstateId) WHERE Kind='build' AND Status&lt;&gt;'claimed'</c> (§10.2).
    /// Дублировать <c>ready/claimed</c> в слоте нельзя — иначе появятся два источника истины
    /// и конфликт с политикой U1 (момент применения уровня).
    /// </summary>
    public class EstateBuildSlot
    {
        /// <summary>Поместье и одновременно ключ слота: у поместья ровно одна такая строка.</summary>
        public string EstateId { get; set; } = string.Empty;

        /// <summary>Момент создания слота (UTC); заполняется вместе с поместьем.</summary>
        public DateTime CreatedAtUtc { get; set; }

        /// <summary>Навигация к поместью (для выборок и каскада).</summary>
        public Estate? Estate { get; set; }
    }
}
