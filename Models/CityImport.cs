using System.Collections.Generic;

namespace AncientServer.Models
{
    /// <summary>
    /// Один город, разобранный из листа «Города версия 2» (D04). Одна ячейка названия
    /// (U, V, W или X) — один город; пять городов строки делят общий <see cref="SourceId"/>.
    /// Запись не содержит ID контента: он появится при импорте, вопрос дискриминатора
    /// ID при уникальных названиях ещё не решён (CITY-IMPORT-MAP.md §9.1, §10.4).
    /// </summary>
    public sealed class CityImportRecord
    {
        /// <summary>Номер строки из колонки T («№»), 1–120; не является ID контента.</summary>
        public int SourceId { get; init; }

        /// <summary>Уровень города 1–5 из колонки S («N уровень»).</summary>
        public int Level { get; init; }

        /// <summary>Континент 1–4 по колонкам U, V, W, X.</summary>
        public int ContinentId { get; init; }

        /// <summary>Название как в источнике (обрезаны только внешние пробелы).</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// Текст баффа из колонки Y как в источнике: внешние пробелы обрезаны, внутренние
        /// (включая двойные) сохранены. Разбор типа/значения — не эта задача.
        /// </summary>
        public string Buff { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки уровня, например S3.</summary>
        public string LevelCell { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки номера, например T3.</summary>
        public string SourceIdCell { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки названия, например U3.</summary>
        public string NameCell { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки баффа, например Y3.</summary>
        public string BuffCell { get; init; } = string.Empty;
    }

    /// <summary>Коды ошибок разбора городов (D04). Стабильны для тестов и будущего импорта.</summary>
    public static class CityImportErrorCodes
    {
        public const string SheetMissing = "SHEET_MISSING";
        public const string LevelMissing = "LEVEL_MISSING";
        public const string LevelInvalid = "LEVEL_INVALID";
        public const string LevelOutOfRange = "LEVEL_OUT_OF_RANGE";
        public const string SourceIdMissing = "SOURCE_ID_MISSING";
        public const string SourceIdInvalid = "SOURCE_ID_INVALID";
        public const string SourceIdDuplicate = "SOURCE_ID_DUPLICATE";
        public const string NameMissing = "NAME_MISSING";
        public const string NameDuplicate = "NAME_DUPLICATE";
        public const string BuffMissing = "BUFF_MISSING";
        public const string RowGap = "ROW_GAP";
    }

    /// <summary>Ошибка разбора с листом и ячейкой источника.</summary>
    public sealed class CityImportError
    {
        public CityImportError(string code, string sheet, string cell, string message)
        {
            Code = code;
            Sheet = sheet;
            Cell = cell;
            Message = message;
        }

        public string Code { get; }

        /// <summary>Имя листа книги.</summary>
        public string Sheet { get; }

        /// <summary>
        /// A1-адрес ячейки; пустая строка, если ошибка относится к листу целиком
        /// (например, лист не найден).
        /// </summary>
        public string Cell { get; }

        public string Message { get; }

        public override string ToString() =>
            string.IsNullOrEmpty(Cell)
                ? $"{Code} [{Sheet}]: {Message}"
                : $"{Code} [{Sheet}!{Cell}]: {Message}";
    }

    /// <summary>
    /// Результат разбора: записи и ошибки. Записи возвращаются и при ошибках в других
    /// ячейках, но импорт обязан требовать <see cref="IsValid"/> до записи в БД.
    /// </summary>
    public sealed class CityImportResult
    {
        public CityImportResult(
            string sheetName,
            IReadOnlyList<CityImportRecord> cities,
            IReadOnlyList<CityImportError> errors)
        {
            SheetName = sheetName;
            Cities = cities;
            Errors = errors;
        }

        public string SheetName { get; }

        public IReadOnlyList<CityImportRecord> Cities { get; }

        public IReadOnlyList<CityImportError> Errors { get; }

        public bool IsValid => Errors.Count == 0;
    }
}
