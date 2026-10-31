using System;

namespace AncientServer.Models
{
    /// <summary>
    /// S15: отметка о прохождении подземелья конкретным игроком за конкретные сутки.
    ///
    /// Источник правила: /Users/yarul/Downloads/логика мира.docx, §3.4 —
    /// «любой игрок может побывать в каждом подземелье раз в сутки, обновляются
    /// с началом нового дня». То есть ограничение персональное (игрок + подземелье)
    /// и суточное, а не общее для города и не скользящие 24 часа от последнего прохода.
    ///
    /// Суррогатного ключа нет: (PlayerId, DungeonId, CompletedOn) — естественный
    /// первичный ключ, он же не даёт записать два прохождения за одни сутки.
    /// </summary>
    public class DungeonCompletion
    {
        public string PlayerId { get; set; } = string.Empty;
        public string DungeonId { get; set; } = string.Empty;

        /// <summary>Сутки прохождения в UTC (серверное время).</summary>
        public DateOnly CompletedOn { get; set; }

        /// <summary>Момент начисления награды — для разбора, в допуске не участвует.</summary>
        public DateTime CompletedAtUtc { get; set; }
    }
}
