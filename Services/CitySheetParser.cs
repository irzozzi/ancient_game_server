using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AncientServer.Models;
using ExcelDataReader;

namespace AncientServer.Services
{
    /// <summary>
    /// D04: разбор листа «Города версия 2» книги «Города.xlsx» в типизированные записи.
    /// Ничего не пишет в БД и не меняет исходную книгу (файл открывается только на чтение).
    ///
    /// Разбирается только блок четырёх континентов: уровень S, номер T, названия U–X,
    /// общий бафф Y. Блок Энтелия (AA–AD) и строка центров (S/AA = «Центр» в строке 129)
    /// намеренно не разбираются: вопросы CITY-IMPORT-MAP.md §10.1–10.2 не решены.
    /// </summary>
    public static class CitySheetParser
    {
        /// <summary>Точное имя выбранного листа (D03: CITY-IMPORT-MAP.md §1).</summary>
        public const string SheetName = "Города версия 2";

        /// <summary>Первая строка данных (1-based): строки 1–2 — заголовки.</summary>
        public const int FirstDataRow = 3;

        private const int LevelColumn = 19;           // S
        private const int SourceIdColumn = 20;        // T
        private const int FirstContinentColumn = 21;  // U
        private const int ContinentCount = 4;         // U, V, W, X
        private const int BuffColumn = 25;            // Y

        private const int MinLevel = 1;
        private const int MaxLevel = 5;
        private const string CenterRowMarker = "Центр";

        private static readonly Regex LevelPattern = new(
            @"^(\d{1,3})\s+уровень$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Читает выбранный лист книги. Бросает исключения только на ошибках ввода-вывода.</summary>
        public static CityImportResult ParseFile(string filePath) => ParseFile(filePath, SheetName);

        /// <summary>
        /// Читает указанный лист книги; отсутствие листа возвращается ошибкой
        /// <see cref="CityImportErrorCodes.SheetMissing"/>, а не исключением.
        /// </summary>
        public static CityImportResult ParseFile(string filePath, string sheetName)
        {
            if (filePath is null) throw new ArgumentNullException(nameof(filePath));
            if (string.IsNullOrWhiteSpace(sheetName))
                throw new ArgumentException("Имя листа не задано.", nameof(sheetName));

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            // FileAccess.Read + FileShare.Read: исходный XLSX не изменяется.
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = ExcelReaderFactory.CreateReader(stream);
            using var dataSet = reader.AsDataSet();

            var table = dataSet.Tables
                .Cast<DataTable>()
                .FirstOrDefault(t => string.Equals(t.TableName, sheetName, StringComparison.Ordinal));

            if (table is null)
            {
                string available = string.Join(", ", dataSet.Tables.Cast<DataTable>().Select(t => $"«{t.TableName}»"));
                var error = new CityImportError(
                    CityImportErrorCodes.SheetMissing,
                    sheetName,
                    string.Empty,
                    $"В книге нет листа «{sheetName}». Листы книги: {available}.");
                return new CityImportResult(sheetName, Array.Empty<CityImportRecord>(), new[] { error });
            }

            return ParseRows(sheetName, ToRows(table));
        }

        /// <summary>
        /// Разбирает строки листа без Excel. <paramref name="rows"/> — строки книги в порядке
        /// Excel (rows[0] = строка 1), значения ячеек — текст или null. Нужен тестам и повторному
        /// использованию уже прочитанного листа.
        /// </summary>
        public static CityImportResult ParseRows(string sheetName, IReadOnlyList<IReadOnlyList<string?>> rows)
        {
            if (sheetName is null) throw new ArgumentNullException(nameof(sheetName));
            if (rows is null) throw new ArgumentNullException(nameof(rows));

            var cities = new List<CityImportRecord>();
            var errors = new List<CityImportError>();
            var nameOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sourceIdOwners = new Dictionary<int, string>();
            int? gapStart = null;

            for (int rowNumber = FirstDataRow; rowNumber <= rows.Count; rowNumber++)
            {
                var row = rows[rowNumber - 1];
                var names = new string?[ContinentCount];
                for (int i = 0; i < ContinentCount; i++)
                    names[i] = CellText(row, FirstContinentColumn + i);

                string? levelText = CellText(row, LevelColumn);
                string? sourceIdText = CellText(row, SourceIdColumn);
                string? buffText = CellText(row, BuffColumn);

                bool hasAnyValue = HasValue(levelText)
                    || HasValue(sourceIdText)
                    || HasValue(buffText)
                    || names.Any(HasValue);

                if (!hasAnyValue)
                {
                    // Пустые строки 123–128 после данных и пустые строки-пропуски внутри данных.
                    gapStart ??= rowNumber;
                    continue;
                }

                if (string.Equals(levelText?.Trim(), CenterRowMarker, StringComparison.OrdinalIgnoreCase))
                {
                    // Строка 129: названия центров без уровня/номера/баффа. Импорт центров — открытый
                    // продуктовый вопрос (CITY-IMPORT-MAP.md §10.2), поэтому данные здесь завершаются.
                    break;
                }

                if (gapStart is int gapRow)
                {
                    string gapText = gapRow == rowNumber - 1
                        ? $"Строка {gapRow} пуста внутри данных"
                        : $"Строки {gapRow}–{rowNumber - 1} пусты внутри данных";
                    errors.Add(new CityImportError(
                        CityImportErrorCodes.RowGap,
                        sheetName,
                        CellReference(LevelColumn, gapRow),
                        $"{gapText}; данные продолжаются в строке {rowNumber}."));
                    gapStart = null;
                }

                string levelCell = CellReference(LevelColumn, rowNumber);
                string sourceIdCell = CellReference(SourceIdColumn, rowNumber);
                string buffCell = CellReference(BuffColumn, rowNumber);

                bool levelOk = TryReadLevel(levelText, out int level, out string levelCode, out string levelMessage);
                if (!levelOk)
                    errors.Add(new CityImportError(levelCode, sheetName, levelCell, levelMessage));

                bool sourceIdOk = TryReadSourceId(
                    sourceIdText, out int sourceId, out string sourceIdCode, out string sourceIdMessage);
                if (!sourceIdOk)
                    errors.Add(new CityImportError(sourceIdCode, sheetName, sourceIdCell, sourceIdMessage));

                bool buffOk = HasValue(buffText);
                if (!buffOk)
                {
                    errors.Add(new CityImportError(
                        CityImportErrorCodes.BuffMissing,
                        sheetName,
                        buffCell,
                        "Не задан общий бафф континентов U–X (ячейка Y)."));
                }

                // Без уровня, номера или баффа строку нельзя превратить в записи: эти значения
                // общие для четырёх городов строки.
                if (!levelOk || !sourceIdOk || !buffOk)
                    continue;

                if (sourceIdOwners.TryGetValue(sourceId, out var firstSourceIdCell))
                {
                    errors.Add(new CityImportError(
                        CityImportErrorCodes.SourceIdDuplicate,
                        sheetName,
                        sourceIdCell,
                        $"Номер источника {sourceId} уже встречался в ячейке {firstSourceIdCell}."));
                    continue;
                }

                sourceIdOwners.Add(sourceId, sourceIdCell);

                for (int i = 0; i < ContinentCount; i++)
                {
                    int continentId = i + 1;
                    int column = FirstContinentColumn + i;
                    string nameCell = CellReference(column, rowNumber);
                    string name = names[i]?.Trim() ?? string.Empty;

                    if (name.Length == 0)
                    {
                        errors.Add(new CityImportError(
                            CityImportErrorCodes.NameMissing,
                            sheetName,
                            nameCell,
                            $"Не задано название города континента {continentId}."));
                        continue;
                    }

                    if (nameOwners.TryGetValue(name, out var firstNameCell))
                    {
                        errors.Add(new CityImportError(
                            CityImportErrorCodes.NameDuplicate,
                            sheetName,
                            nameCell,
                            $"Название «{name}» уже встречалось в ячейке {firstNameCell}."));
                        continue;
                    }

                    nameOwners.Add(name, nameCell);

                    cities.Add(new CityImportRecord
                    {
                        SourceId = sourceId,
                        Level = level,
                        ContinentId = continentId,
                        Name = name,
                        Buff = buffText!.Trim(),
                        LevelCell = levelCell,
                        SourceIdCell = sourceIdCell,
                        NameCell = nameCell,
                        BuffCell = buffCell
                    });
                }
            }

            return new CityImportResult(sheetName, cities.AsReadOnly(), errors.AsReadOnly());
        }

        private static bool TryReadLevel(
            string? text, out int level, out string code, out string message)
        {
            level = 0;

            if (!HasValue(text))
            {
                code = CityImportErrorCodes.LevelMissing;
                message = "Не задан уровень города.";
                return false;
            }

            string trimmed = text!.Trim();
            Match match = LevelPattern.Match(trimmed);
            if (!match.Success
                || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out level))
            {
                code = CityImportErrorCodes.LevelInvalid;
                message = $"Уровень «{trimmed}» не соответствует формату «N уровень».";
                return false;
            }

            if (level < MinLevel || level > MaxLevel)
            {
                code = CityImportErrorCodes.LevelOutOfRange;
                message = $"Уровень {level} вне диапазона {MinLevel}–{MaxLevel} блока четырёх континентов.";
                return false;
            }

            code = string.Empty;
            message = string.Empty;
            return true;
        }

        private static bool TryReadSourceId(
            string? text, out int sourceId, out string code, out string message)
        {
            sourceId = 0;

            if (!HasValue(text))
            {
                code = CityImportErrorCodes.SourceIdMissing;
                message = "Не задан номер источника (колонка T «№»).";
                return false;
            }

            string trimmed = text!.Trim();
            if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out sourceId)
                || sourceId <= 0)
            {
                code = CityImportErrorCodes.SourceIdInvalid;
                message = $"Номер источника «{trimmed}» не является положительным целым числом.";
                return false;
            }

            code = string.Empty;
            message = string.Empty;
            return true;
        }

        private static List<IReadOnlyList<string?>> ToRows(DataTable table)
        {
            var rows = new List<IReadOnlyList<string?>>(table.Rows.Count);

            foreach (DataRow dataRow in table.Rows)
            {
                var values = new string?[table.Columns.Count];
                for (int column = 0; column < table.Columns.Count; column++)
                    values[column] = ToCellText(dataRow[column]);
                rows.Add(values);
            }

            return rows;
        }

        private static string? ToCellText(object? value) => value switch
        {
            null => null,
            DBNull => null,
            string text => text,
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            DateTime date => date.ToString("o", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)
        };

        private static string? CellText(IReadOnlyList<string?> row, int column)
            => column >= 1 && column <= row.Count ? row[column - 1] : null;

        private static bool HasValue(string? text) => !string.IsNullOrWhiteSpace(text);

        /// <summary>1-based колонка и строка → A1-адрес (например, 19, 3 → S3).</summary>
        private static string CellReference(int column, int row)
        {
            if (column < 1) throw new ArgumentOutOfRangeException(nameof(column));
            if (row < 1) throw new ArgumentOutOfRangeException(nameof(row));

            var builder = new StringBuilder();
            int value = column;
            while (value > 0)
            {
                value--;
                builder.Insert(0, (char)('A' + value % 26));
                value /= 26;
            }

            return builder.Append(row.ToString(CultureInfo.InvariantCulture)).ToString();
        }
    }
}
