using System.Collections.Generic;

namespace AncientServer.Models
{
    /// <summary>
    /// Класс моба (D09). Соответствие колонкам листа `Аналитика общая` книги
    /// `характеристики мобы.xlsx`: Warrior = E «Сила воитель», Hunter = F «Сила Охотник»,
    /// Sorcerer = G «Сила чародей», Healer = H «Сила целитель».
    /// Это домен мобов, а не <c>HeroClass</c>: у героев перенесены только воитель и охотник
    /// (D07/D08), и мобы не должны зависеть от калькулятора героя (MOB-STATS-SPEC §0, M-01).
    /// </summary>
    public enum MobClass
    {
        /// <summary>Воитель — колонка E.</summary>
        Warrior = 1,

        /// <summary>Охотник — колонка F.</summary>
        Hunter = 2,

        /// <summary>Чародей — колонка G.</summary>
        Sorcerer = 3,

        /// <summary>Целитель — колонка H.</summary>
        Healer = 4
    }

    /// <summary>
    /// Редкость эталонного профиля из колонки D листа `Аналитика общая`. Значения — слова
    /// книги; в таблице силы встречаются только Green (`зеленый`) и Blue (`синий`),
    /// остальные два оставлены, чтобы разбор не терял данные при смене версии книги.
    /// </summary>
    public enum MobRarity
    {
        /// <summary>`зеленый` — первая группа континентов, лагеря 1–30.</summary>
        Green = 1,

        /// <summary>`синий` — территории Этелия, лагеря 26–55.</summary>
        Blue = 2,

        /// <summary>`фиолетовый` — в таблице силы не встречается.</summary>
        Purple = 3,

        /// <summary>`золотой` — в таблице силы не встречается.</summary>
        Gold = 4
    }

    /// <summary>Вид территории из колонки B: номерная территория или `Центр` без номера.</summary>
    public enum MobTerritoryKind
    {
        /// <summary>`Территория N`, N = 1…11.</summary>
        Territory = 1,

        /// <summary>`Центр` — уровень территории в источнике не задан.</summary>
        Center = 2
    }

    /// <summary>
    /// Один профиль силы моба (D09): строка листа `Аналитика общая` × класс. Уровень лагеря,
    /// уровень территории и уровень моба — **разные** поля (MOB-STATS-SPEC §2, M-13):
    /// лагерь — номер на карте, территория — блок книги, уровень моба — уровень эталонного
    /// профиля героя из колонки D. Значение <see cref="Strength"/> прочитано из книги и не
    /// пересчитывается через таблицу героев.
    /// </summary>
    public sealed class MobStatsRecord
    {
        /// <summary>Номер строки листа (1-based); позиция строки не является ID.</summary>
        public int SourceRow { get; init; }

        /// <summary>
        /// Нормализованный континент из колонки A: `Матория/Гранивент/Термалия/Лумания`
        /// или `Этелий`. Переводы строк и пустые части объединённой ячейки убраны.
        /// </summary>
        public string ContinentGroup { get; init; } = string.Empty;

        /// <summary>`Территория` или `Центр` — вид территории (колонка B).</summary>
        public MobTerritoryKind TerritoryKind { get; init; }

        /// <summary>Номер территории 1–11; <c>null</c> для `Центр`.</summary>
        public int? TerritoryLevel { get; init; }

        /// <summary>Метка территории как в книге (обрезаны только внешние пробелы).</summary>
        public string TerritoryLabel { get; init; } = string.Empty;

        /// <summary>Уровень лагеря 1–55 из колонки C (`Уровень N`).</summary>
        public int CampLevel { get; init; }

        /// <summary>Уровень эталонного профиля героя из колонки D.</summary>
        public int MobLevel { get; init; }

        /// <summary>Звёзды эталонного профиля героя из колонки D.</summary>
        public int MobStars { get; init; }

        /// <summary>Редкость эталонного профиля героя из колонки D.</summary>
        public MobRarity MobRarity { get; init; }

        /// <summary>Класс моба — колонка E, F, G или H.</summary>
        public MobClass MobClass { get; init; }

        /// <summary>
        /// Сила моба (безразмерный индекс «общей мощи») из своей колонки класса.
        /// Без округления, в decimal: в книге значения вида `1074879.51475504`.
        /// </summary>
        public decimal Strength { get; init; }

        /// <summary>A1-адрес ячейки уровня лагеря, например C2.</summary>
        public string CampLevelCell { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки профиля моба, например D2.</summary>
        public string MobProfileCell { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки силы, например E2; у каждой записи свой.</summary>
        public string StrengthCell { get; init; } = string.Empty;
    }

    /// <summary>Коды ошибок разбора мобов (D09). Стабильны для тестов и отчётов.</summary>
    public static class MobStatsErrorCodes
    {
        public const string SheetMissing = "SHEET_MISSING";
        public const string HeaderMismatch = "HEADER_MISMATCH";
        public const string NoDataRows = "NO_DATA_ROWS";
        public const string RowGap = "ROW_GAP";
        public const string ContinentMissing = "CONTINENT_MISSING";
        public const string TerritoryMissing = "TERRITORY_MISSING";
        public const string TerritoryInvalid = "TERRITORY_INVALID";
        public const string TerritoryOutOfRange = "TERRITORY_OUT_OF_RANGE";
        public const string CampLevelMissing = "CAMP_LEVEL_MISSING";
        public const string CampLevelInvalid = "CAMP_LEVEL_INVALID";
        public const string CampLevelOutOfRange = "CAMP_LEVEL_OUT_OF_RANGE";
        public const string CampLevelSequence = "CAMP_LEVEL_SEQUENCE";
        public const string CampLevelDuplicate = "CAMP_LEVEL_DUPLICATE";
        public const string MobProfileInvalid = "MOB_PROFILE_INVALID";
        public const string MobProfileOutOfRange = "MOB_PROFILE_OUT_OF_RANGE";
        public const string StrengthMissing = "STRENGTH_MISSING";
        public const string StrengthInvalid = "STRENGTH_INVALID";
    }

    /// <summary>Ошибка разбора с листом и ячейкой источника (как <c>CityImportError</c>).</summary>
    public sealed class MobStatsError
    {
        public MobStatsError(string code, string sheet, string cell, string message)
        {
            Code = code;
            Sheet = sheet;
            Cell = cell;
            Message = message;
        }

        public string Code { get; }

        /// <summary>Имя листа книги.</summary>
        public string Sheet { get; }

        /// <summary>A1-адрес ячейки; пустая строка, если ошибка относится к листу целиком.</summary>
        public string Cell { get; }

        public string Message { get; }

        public override string ToString() =>
            string.IsNullOrEmpty(Cell)
                ? $"{Code} [{Sheet}]: {Message}"
                : $"{Code} [{Sheet}!{Cell}]: {Message}";
    }

    /// <summary>
    /// Результат разбора таблицы силы мобов: записи и ошибки. Записи возвращаются и при
    /// ошибках в других строках, но использовать данные можно только при <see cref="IsValid"/>.
    /// </summary>
    public sealed class MobStatsResult
    {
        public MobStatsResult(
            string sheetName,
            IReadOnlyList<MobStatsRecord> records,
            IReadOnlyList<MobStatsError> errors)
        {
            SheetName = sheetName;
            Records = records;
            Errors = errors;
        }

        public string SheetName { get; }

        /// <summary>Профили силы: 4 записи на строку листа (по классам).</summary>
        public IReadOnlyList<MobStatsRecord> Records { get; }

        public IReadOnlyList<MobStatsError> Errors { get; }

        public bool IsValid => Errors.Count == 0;
    }
}
