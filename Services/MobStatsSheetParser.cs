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
    /// D09: разбор листа «Аналитика общая» книги «характеристики мобы.xlsx» в профили силы
    /// мобов. Ничего не пишет в БД и не меняет исходную книгу (файл открывается только на
    /// чтение). Спецификация — ai-memory/MOB-STATS-SPEC.md.
    ///
    /// Разбирается только таблица силы: колонки A (континент), B (территория), C (уровень
    /// лагеря), D (уровень эталонного профиля моба) и E–H (сила четырёх классов).
    /// Классовые листы этой же книги не читаются: они скопированы с таблицы героя и содержат
    /// 11 794 `#REF!`; числа мобов берутся только из «Аналитика общая» (спецификация §0,
    /// правило M-01). Имена мобов, ростер лагеря и навыки — не эта задача (§12).
    /// </summary>
    public static class MobStatsSheetParser
    {
        /// <summary>Точное имя листа таблицы силы.</summary>
        public const string SheetName = "Аналитика общая";

        /// <summary>Строка шапки (1-based).</summary>
        public const int HeaderRow = 1;

        /// <summary>Первая строка данных (1-based).</summary>
        public const int FirstDataRow = 2;

        /// <summary>Минимальный уровень лагеря.</summary>
        public const int MinCampLevel = 1;

        /// <summary>Максимальный уровень лагеря: последняя строка листа — «Уровень 55».</summary>
        public const int MaxCampLevel = 55;

        /// <summary>Минимальный номер территории.</summary>
        public const int MinTerritoryLevel = 1;

        /// <summary>Максимальный номер территории: `Территория 11` у Этелия.</summary>
        public const int MaxTerritoryLevel = 11;

        /// <summary>Минимальный уровень эталонного профиля моба.</summary>
        public const int MinMobLevel = 1;

        /// <summary>
        /// Максимальный уровень эталонного профиля: домен таблицы героя 1…250
        /// (HERO-STATS-SPEC §2); в таблице силы встречается до 220.
        /// </summary>
        public const int MaxMobLevel = 250;

        /// <summary>Минимальное число звёзд профиля.</summary>
        public const int MinMobStars = 1;

        /// <summary>Максимальное число звёзд профиля: таблица звёзд книги героя (1…12).</summary>
        public const int MaxMobStars = 12;

        /// <summary>Метка территории без номера (строка 27 листа).</summary>
        public const string CenterTerritoryLabel = "Центр";

        private const int ContinentColumn = 1;      // A
        private const int TerritoryColumn = 2;      // B
        private const int CampLevelColumn = 3;      // C
        private const int MobProfileColumn = 4;     // D
        private const int FirstStrengthColumn = 5;  // E

        /// <summary>Классы в порядке колонок E, F, G, H.</summary>
        public static readonly IReadOnlyList<MobClass> ClassesInColumnOrder = new[]
        {
            MobClass.Warrior, MobClass.Hunter, MobClass.Sorcerer, MobClass.Healer
        };

        /// <summary>Ожидаемая шапка строки 1 — тексты книги без изменений.</summary>
        public static readonly IReadOnlyList<string> ExpectedHeaders = new[]
        {
            "Континент", "Уровень Территории", "Уровень лагеря", "Уровень моба",
            "Сила воитель", "Сила Охотник", "Сила чародей", "Сила целитель"
        };

        private static readonly Regex CampLevelPattern = new(
            @"^Уровень\s+(\d{1,3})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TerritoryPattern = new(
            @"^Территория\s+(\d{1,2})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// Колонка D: «20 уровень и 2 звезда - зеленый персонаж». В книге слово «звезда»
        /// всегда в единственном числе, дефис с пробелами, редкость — строчными.
        /// </summary>
        private static readonly Regex MobProfilePattern = new(
            @"^(\d{1,3})\s+уровень\s+и\s+(\d{1,2})\s+звезда\s*-\s*(зеленый|синий|фиолетовый|золотой)\s+персонаж$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Читает лист «Аналитика общая» книги.</summary>
        public static MobStatsResult ParseFile(string filePath) => ParseFile(filePath, SheetName);

        /// <summary>
        /// Читает указанный лист книги; отсутствие листа возвращается ошибкой
        /// <see cref="MobStatsErrorCodes.SheetMissing"/>, а не исключением.
        /// </summary>
        public static MobStatsResult ParseFile(string filePath, string sheetName)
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
                var error = new MobStatsError(
                    MobStatsErrorCodes.SheetMissing,
                    sheetName,
                    string.Empty,
                    $"В книге нет листа «{sheetName}». Листы книги: {available}.");
                return new MobStatsResult(sheetName, Array.Empty<MobStatsRecord>(), new[] { error });
            }

            return ParseRows(sheetName, ToRows(table));
        }

        private static MobStatsResult HeaderMismatch(string sheetName, string message) =>
            new(
                sheetName,
                Array.Empty<MobStatsRecord>(),
                new[]
                {
                    new MobStatsError(MobStatsErrorCodes.HeaderMismatch, sheetName, string.Empty, message)
                });

        /// <summary>
        /// Проверяет шапку строки 1. Возвращает текст проблемы или <c>null</c>, если шапка
        /// совпала: колонки нельзя угадывать, иначе сила попадёт не тому классу (M-02).
        /// </summary>
        private static string? CheckHeader(IReadOnlyList<string?> header)
        {
            var problems = new List<string>();
            for (int i = 0; i < ExpectedHeaders.Count; i++)
            {
                string expected = ExpectedHeaders[i];
                string actual = CellText(header, i + 1)?.Trim() ?? string.Empty;
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    problems.Add(
                        $"{CellReference(i + 1, HeaderRow)}: ожидалось «{expected}», получено «{actual}»");
                }
            }

            return problems.Count == 0
                ? null
                : "Шапка листа не совпала с ожидаемой: " + string.Join("; ", problems) + ".";
        }

        /// <summary>
        /// Разбирает строки листа без Excel. <paramref name="rows"/> — строки книги в порядке
        /// Excel (rows[0] = строка 1), значения ячеек — текст или null. Нужен тестам и
        /// повторному использованию уже прочитанного листа.
        /// </summary>
        public static MobStatsResult ParseRows(string sheetName, IReadOnlyList<IReadOnlyList<string?>> rows)
        {
            if (sheetName is null) throw new ArgumentNullException(nameof(sheetName));
            if (rows is null) throw new ArgumentNullException(nameof(rows));
            if (rows.Count < HeaderRow)
                return HeaderMismatch(sheetName, "Лист пуст: нет строки шапки.");

            string? headerProblem = CheckHeader(rows[HeaderRow - 1]);
            if (headerProblem is not null)
                return HeaderMismatch(sheetName, headerProblem);

            var records = new List<MobStatsRecord>();
            var errors = new List<MobStatsError>();
            var campOwners = new Dictionary<string, string>(StringComparer.Ordinal);

            string? continent = null;
            string? territoryLabel = null;
            MobTerritoryKind territoryKind = MobTerritoryKind.Territory;
            int? territoryLevel = null;

            // Границы блока территории: внутри блока лагеря идут по +1 (M-03).
            string? blockKey = null;
            int? expectedCamp = null;
            int? gapStart = null;
            bool producedRecords = false;

            for (int rowNumber = FirstDataRow; rowNumber <= rows.Count; rowNumber++)
            {
                var row = rows[rowNumber - 1];
                string? continentText = CellText(row, ContinentColumn);
                string? territoryText = CellText(row, TerritoryColumn);
                string? campText = CellText(row, CampLevelColumn);
                string? profileText = CellText(row, MobProfileColumn);
                var strengthTexts = new string?[ClassesInColumnOrder.Count];
                for (int i = 0; i < strengthTexts.Length; i++)
                    strengthTexts[i] = CellText(row, FirstStrengthColumn + i);

                bool hasAnyValue = HasValue(continentText)
                    || HasValue(territoryText)
                    || HasValue(campText)
                    || HasValue(profileText)
                    || strengthTexts.Any(HasValue);

                if (!hasAnyValue)
                {
                    gapStart ??= rowNumber;
                    continue;
                }

                if (gapStart is int gapRow)
                {
                    string gapText = gapRow == rowNumber - 1
                        ? $"Строка {gapRow} пуста внутри данных"
                        : $"Строки {gapRow}–{rowNumber - 1} пусты внутри данных";
                    errors.Add(new MobStatsError(
                        MobStatsErrorCodes.RowGap,
                        sheetName,
                        CellReference(FirstStrengthColumn, gapRow),
                        $"{gapText}; данные продолжаются в строке {rowNumber}."));
                    gapStart = null;
                }

                string continentCell = CellReference(ContinentColumn, rowNumber);
                string territoryCell = CellReference(TerritoryColumn, rowNumber);
                string campCell = CellReference(CampLevelColumn, rowNumber);
                string profileCell = CellReference(MobProfileColumn, rowNumber);

                if (HasValue(continentText))
                {
                    string normalized = NormalizeContinent(continentText!);
                    if (normalized.Length == 0)
                    {
                        errors.Add(new MobStatsError(
                            MobStatsErrorCodes.ContinentMissing,
                            sheetName,
                            continentCell,
                            $"Континент «{continentText}» не содержит названий."));
                        continent = null;
                        continue;
                    }

                    continent = normalized;
                }

                if (continent is null)
                {
                    errors.Add(new MobStatsError(
                        MobStatsErrorCodes.ContinentMissing,
                        sheetName,
                        continentCell,
                        "Не задан континент: объединённая ячейка колонки A пуста."));
                    continue;
                }

                if (HasValue(territoryText))
                {
                    if (!TryReadTerritory(
                        territoryText, out MobTerritoryKind parsedKind, out int? parsedTerritoryLevel,
                        out string parsedTerritoryLabel, out string territoryCode, out string territoryMessage))
                    {
                        errors.Add(new MobStatsError(territoryCode, sheetName, territoryCell, territoryMessage));
                        continue;
                    }

                    territoryKind = parsedKind;
                    territoryLevel = parsedTerritoryLevel;
                    territoryLabel = parsedTerritoryLabel;
                }

                if (territoryLabel is null)
                {
                    errors.Add(new MobStatsError(
                        MobStatsErrorCodes.TerritoryMissing,
                        sheetName,
                        territoryCell,
                        "Не задана территория: объединённая ячейка колонки B пуста."));
                    continue;
                }

                string currentBlock = $"{continent}|{territoryLabel}";
                if (!string.Equals(blockKey, currentBlock, StringComparison.Ordinal))
                {
                    blockKey = currentBlock;
                    expectedCamp = null;
                }

                if (!TryReadCampLevel(campText, out int campLevel, out string campCode, out string campMessage))
                {
                    errors.Add(new MobStatsError(campCode, sheetName, campCell, campMessage));
                    continue;
                }

                if (expectedCamp is int expected && campLevel != expected)
                {
                    errors.Add(new MobStatsError(
                        MobStatsErrorCodes.CampLevelSequence,
                        sheetName,
                        campCell,
                        $"В блоке «{territoryLabel}» ожидался лагерь {expected}, получен {campLevel}."));
                }

                expectedCamp = campLevel + 1;

                string ownerKey =
                    $"{continent}|{territoryKind}|" +
                    $"{(territoryLevel is int level ? level.ToString(CultureInfo.InvariantCulture) : "-")}|" +
                    campLevel.ToString(CultureInfo.InvariantCulture);
                if (campOwners.TryGetValue(ownerKey, out string? firstCampCell))
                {
                    errors.Add(new MobStatsError(
                        MobStatsErrorCodes.CampLevelDuplicate,
                        sheetName,
                        campCell,
                        $"Лагерь {campLevel} территории «{territoryLabel}» уже встречался в ячейке {firstCampCell}."));
                    continue;
                }

                if (!TryReadMobProfile(
                    profileText, out int mobLevel, out int mobStars, out MobRarity rarity,
                    out string profileCode, out string profileMessage))
                {
                    errors.Add(new MobStatsError(profileCode, sheetName, profileCell, profileMessage));
                    continue;
                }

                var strengths = new decimal[ClassesInColumnOrder.Count];
                bool strengthsOk = true;
                for (int i = 0; i < strengths.Length; i++)
                {
                    string strengthCell = CellReference(FirstStrengthColumn + i, rowNumber);
                    if (!TryReadStrength(
                        strengthTexts[i], out strengths[i], out string strengthCode, out string strengthMessage))
                    {
                        errors.Add(new MobStatsError(strengthCode, sheetName, strengthCell, strengthMessage));
                        strengthsOk = false;
                    }
                }

                // Строка описывает один профиль: без всех четырёх сил она не даёт записей,
                // иначе набор «4 записи на строку» перестаёт быть полным (M-08).
                if (!strengthsOk)
                    continue;

                campOwners.Add(ownerKey, campCell);
                producedRecords = true;

                for (int i = 0; i < ClassesInColumnOrder.Count; i++)
                {
                    records.Add(new MobStatsRecord
                    {
                        SourceRow = rowNumber,
                        ContinentGroup = continent,
                        TerritoryKind = territoryKind,
                        TerritoryLevel = territoryLevel,
                        TerritoryLabel = territoryLabel,
                        CampLevel = campLevel,
                        MobLevel = mobLevel,
                        MobStars = mobStars,
                        MobRarity = rarity,
                        MobClass = ClassesInColumnOrder[i],
                        Strength = strengths[i],
                        CampLevelCell = campCell,
                        MobProfileCell = profileCell,
                        StrengthCell = CellReference(FirstStrengthColumn + i, rowNumber)
                    });
                }
            }

            if (!producedRecords && errors.Count == 0)
            {
                errors.Add(new MobStatsError(
                    MobStatsErrorCodes.NoDataRows,
                    sheetName,
                    CellReference(CampLevelColumn, FirstDataRow),
                    "После шапки нет ни одной строки данных."));
            }

            return new MobStatsResult(sheetName, records.AsReadOnly(), errors.AsReadOnly());
        }

        /// <summary>
        /// Колонка A объединена на блок: значение содержит переводы строк, слэши и иногда
        /// висящий слэш. Нормализация убирает пустые части, порядок континентов сохраняется.
        /// </summary>
        private static string NormalizeContinent(string text)
        {
            var parts = text
                .Split(new[] { '\n', '\r', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .Where(part => part.Length > 0);

            return string.Join("/", parts);
        }

        /// <summary>Колонка B: `Территория N` (1…11) или `Центр` без номера (M-05).</summary>
        private static bool TryReadTerritory(
            string? text,
            out MobTerritoryKind kind,
            out int? level,
            out string label,
            out string code,
            out string message)
        {
            kind = MobTerritoryKind.Territory;
            level = null;
            label = string.Empty;

            if (!HasValue(text))
            {
                code = MobStatsErrorCodes.TerritoryMissing;
                message = "Не задана территория.";
                return false;
            }

            string trimmed = text!.Trim();
            if (string.Equals(trimmed, CenterTerritoryLabel, StringComparison.OrdinalIgnoreCase))
            {
                kind = MobTerritoryKind.Center;
                label = CenterTerritoryLabel;
                code = string.Empty;
                message = string.Empty;
                return true;
            }

            Match match = TerritoryPattern.Match(trimmed);
            if (!match.Success
                || !int.TryParse(
                    match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                code = MobStatsErrorCodes.TerritoryInvalid;
                message = $"Территория «{trimmed}» не соответствует формату «Территория N» или «Центр».";
                return false;
            }

            if (number < MinTerritoryLevel || number > MaxTerritoryLevel)
            {
                code = MobStatsErrorCodes.TerritoryOutOfRange;
                message = $"Номер территории {number} вне диапазона {MinTerritoryLevel}–{MaxTerritoryLevel}.";
                return false;
            }

            level = number;
            label = trimmed;
            code = string.Empty;
            message = string.Empty;
            return true;
        }

        /// <summary>Колонка C: `Уровень N`, N = 1…55 (M-04).</summary>
        private static bool TryReadCampLevel(
            string? text, out int campLevel, out string code, out string message)
        {
            campLevel = 0;

            if (!HasValue(text))
            {
                code = MobStatsErrorCodes.CampLevelMissing;
                message = "Не задан уровень лагеря.";
                return false;
            }

            string trimmed = text!.Trim();
            Match match = CampLevelPattern.Match(trimmed);
            if (!match.Success
                || !int.TryParse(
                    match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out campLevel))
            {
                code = MobStatsErrorCodes.CampLevelInvalid;
                message = $"Уровень лагеря «{trimmed}» не соответствует формату «Уровень N».";
                return false;
            }

            if (campLevel < MinCampLevel || campLevel > MaxCampLevel)
            {
                code = MobStatsErrorCodes.CampLevelOutOfRange;
                message = $"Уровень лагеря {campLevel} вне диапазона {MinCampLevel}–{MaxCampLevel}.";
                return false;
            }

            code = string.Empty;
            message = string.Empty;
            return true;
        }

        /// <summary>
        /// Колонка D: `&lt;L&gt; уровень и &lt;S&gt; звезда - &lt;редкость&gt; персонаж`
        /// (M-06, M-07). Это метка эталонного профиля героя, а не указание считать его статы.
        /// </summary>
        private static bool TryReadMobProfile(
            string? text,
            out int mobLevel,
            out int mobStars,
            out MobRarity rarity,
            out string code,
            out string message)
        {
            mobLevel = 0;
            mobStars = 0;
            rarity = MobRarity.Green;

            if (!HasValue(text))
            {
                code = MobStatsErrorCodes.MobProfileInvalid;
                message = "Не задан уровень моба (колонка D).";
                return false;
            }

            string trimmed = text!.Trim();
            Match match = MobProfilePattern.Match(trimmed);
            if (!match.Success
                || !int.TryParse(
                    match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out mobLevel)
                || !int.TryParse(
                    match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out mobStars))
            {
                code = MobStatsErrorCodes.MobProfileInvalid;
                message =
                    $"Уровень моба «{trimmed}» не соответствует формату " +
                    "«N уровень и M звезда - редкость персонаж».";
                return false;
            }

            rarity = match.Groups[3].Value.ToLowerInvariant() switch
            {
                "зеленый" => MobRarity.Green,
                "синий" => MobRarity.Blue,
                "фиолетовый" => MobRarity.Purple,
                "золотой" => MobRarity.Gold,
                _ => MobRarity.Green
            };

            if (mobLevel < MinMobLevel || mobLevel > MaxMobLevel)
            {
                code = MobStatsErrorCodes.MobProfileOutOfRange;
                message = $"Уровень моба {mobLevel} вне домена профиля героя {MinMobLevel}–{MaxMobLevel}.";
                return false;
            }

            if (mobStars < MinMobStars || mobStars > MaxMobStars)
            {
                code = MobStatsErrorCodes.MobProfileOutOfRange;
                message = $"Звёзды {mobStars} вне домена профиля героя {MinMobStars}–{MaxMobStars}.";
                return false;
            }

            code = string.Empty;
            message = string.Empty;
            return true;
        }

        /// <summary>
        /// Колонки E–H: сила класса — положительное число без округления (M-08, M-14).
        /// Пустая ячейка и `0` означают отсутствие данных, а не нулевую силу.
        /// </summary>
        private static bool TryReadStrength(
            string? text, out decimal strength, out string code, out string message)
        {
            strength = 0m;

            if (!HasValue(text))
            {
                code = MobStatsErrorCodes.StrengthMissing;
                message = "Не задана сила моба.";
                return false;
            }

            string trimmed = text!.Trim();
            if (!decimal.TryParse(
                trimmed,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out strength))
            {
                code = MobStatsErrorCodes.StrengthInvalid;
                message = $"Сила «{trimmed}» не является числом.";
                return false;
            }

            if (strength <= 0m)
            {
                code = MobStatsErrorCodes.StrengthInvalid;
                message = $"Сила «{trimmed}» не положительна: отсутствие данных не равно нулю.";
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

        /// <summary>1-based колонка и строка → A1-адрес (например, 5, 2 → E2).</summary>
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
