using System;

namespace AncientServer.Models
{
    /// <summary>
    /// E02-02: экземпляр комнаты поместья.
    ///
    /// <see cref="SlotId"/> — стабильный слот комнаты (пример формы из контракта —
    /// <c>capital-1</c>, SERVER-TIME-AND-COMMANDS.md §13); <see cref="Kind"/> — тип комнаты
    /// (<c>kapishche</c>, <c>khranilishche</c>, …; BUILDING-DATA-SPEC.md §2). Это разные вещи:
    /// уникален (EstateId, SlotId), а не (EstateId, Kind). Владелец (2026-11-06) прямо запретил
    /// навязывать уникальность «игрок, тип» всей игре: будущие отдельные открываемые комнаты
    /// могут иметь одинаковый тип, поэтому слот — отдельный стабильный идентификатор.
    ///
    /// <see cref="Level"/> — действующий уровень комнаты 1…35 (BUILDING-DATA-SPEC.md §2:
    /// «уровень 1–35 — это уровень Капище (поместья)», книга `бафы комнат.xlsx`, SB1 `A4:A38`).
    /// Статус операции <c>running/ready/claimed</c> — не уровень и здесь не хранится
    /// (SERVER-TIME-AND-COMMANDS.md §6.1, §12.2): момент применения уровня — политика U1 в E04.
    ///
    /// Комнаты выше уровня Капища не улучшаются — это правило операции старта (E03),
    /// а не ограничение хранения: уровень комнаты хранится как факт и не «исправляется».
    /// </summary>
    public class Room
    {
        /// <summary>Минимальный уровень комнаты (BUILDING-DATA-SPEC.md §2, SB1 `A4`).</summary>
        public const int MinLevel = 1;

        /// <summary>Максимальный уровень комнаты (BUILDING-DATA-SPEC.md §2, SB1 `A38` — 35 уровней).</summary>
        public const int MaxLevel = 35;

        /// <summary>Длина стабильного слота: как у прочих ссылок проекта (`TargetId` ≤ 64).</summary>
        public const int SlotIdMaxLength = 64;

        /// <summary>Длина типа комнаты: как у прочих ссылок проекта (`TargetId` ≤ 64).</summary>
        public const int KindMaxLength = 64;

        /// <summary>ID экземпляра комнаты: GUID в формате `N` (конвенция <see cref="Player.Id"/>).</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Поместье-владелец: <see cref="Estate.Id"/>, внешний ключ с каскадным удалением.</summary>
        public string EstateId { get; set; } = string.Empty;

        /// <summary>Стабильный слот комнаты; уникален в пределах поместья вместе с EstateId.</summary>
        public string SlotId { get; set; } = string.Empty;

        /// <summary>Тип комнаты (slug каталога, BUILDING-DATA-SPEC.md §2); глобально не уникален.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Действующий уровень комнаты 1…35; создаётся с 1 для стартового Капища.</summary>
        public int Level { get; set; } = MinLevel;

        /// <summary>Момент создания экземпляра комнаты (UTC).</summary>
        public DateTime CreatedAtUtc { get; set; }

        /// <summary>Навигация к поместью (для выборок и каскада).</summary>
        public Estate? Estate { get; set; }
    }
}
