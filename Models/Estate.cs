using System;
using System.Collections.Generic;

namespace AncientServer.Models
{
    /// <summary>
    /// E02-02: поместье игрока — основное здание и владелец комнат
    /// (E-OWNER-DECISIONS-20261106, «Поместье и комнаты B1–B5»).
    ///
    /// Уровень поместья здесь не дублируется: он равен уровню комнаты <c>kapishche</c>
    /// (<see cref="Room.Level"/>), потому что «рост Капища повышает уровень поместья».
    /// Отдельная копия в поместье разошлась бы с комнатой и дала бы два ответа на один вопрос.
    ///
    /// Единственный общий строительный слот — <see cref="BuildSlot"/>: отдельная строка
    /// <see cref="EstateBuildSlot"/> с ключом этого поместья. Статус стройки
    /// (<c>running/ready/claimed</c>) в E02-02 не хранится: по SERVER-TIME-AND-COMMANDS.md
    /// §6.1 и §12.2 это состояние операции (E03/E04), а действующий уровень комнаты
    /// от него не зависит.
    ///
    /// Один владелец на поместье и каскадное удаление повторяют принятую конвенцию
    /// владения (владение по JWT и FK, §12.1 п.4; удаление игрока без «сирот» — как
    /// <see cref="PlayerHero"/> и <see cref="DungeonCompletion"/>).
    /// </summary>
    public class Estate
    {
        /// <summary>ID поместья: GUID в формате `N` (конвенция <see cref="Player.Id"/>).</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// Владелец: <see cref="Player.Id"/>, внешний ключ с каскадным удалением.
        /// Владелец всегда берётся из JWT (SERVER-TIME-AND-COMMANDS.md §12.1 п.4),
        /// а не из тела запроса.
        /// </summary>
        public string OwnerId { get; set; } = string.Empty;

        /// <summary>Момент создания поместья (UTC, серверное время).</summary>
        public DateTime CreatedAtUtc { get; set; }

        /// <summary>
        /// Экземпляры комнат. Стабильный слот (<see cref="Room.SlotId"/>) отделён от типа
        /// (<see cref="Room.Kind"/>): одинаковый тип в двух слотах допустим.
        /// </summary>
        public ICollection<Room> Rooms { get; set; } = new List<Room>();

        /// <summary>Единственный общий строительный слот поместья (одна строка на поместье).</summary>
        public EstateBuildSlot? BuildSlot { get; set; }
    }
}
