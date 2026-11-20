using System;
using System.Collections.Generic;

namespace AncientServer.Models;

/// <summary>
/// E02-01: версионируемый каталог одного строительного шага (read-only). Форма повторяет
/// контракт BUILDING-DATA-SPEC.md §11–§12 и оболочку CONTENT-SCHEMA.md §3: элемент — это
/// «комната + уровень», происхождение каждого поля лежит в <see cref="BuildingCatalogItem.Provenance"/>.
/// Каталог не описывает все 35 уровней: в версии 1 только Капище 1→2 и три базовые комнаты 1 уровня.
/// </summary>
internal sealed record BuildingCatalogDocument(
    string? SchemaVersion,
    string? ContentSet,
    int Version,
    string? VersionLabel,
    string? Status,
    string? GeneratedAt,
    IReadOnlyList<BuildingCatalogSourceEntry>? Sources,
    IReadOnlyList<string>? Requires,
    IReadOnlyDictionary<string, string>? FieldUnits,
    IReadOnlyDictionary<string, string>? Rounding,
    IReadOnlyList<string>? UnconfirmedPaths,
    IReadOnlyList<BuildingCatalogItem>? Items,
    string? Digest);

/// <summary>Запись источника пакета (CONTENT-SCHEMA.md §3.3).</summary>
internal sealed record BuildingCatalogSourceEntry(
    string SourceId,
    string File,
    string Sha256,
    string Sheet,
    string? Range,
    string Role,
    string? Note);

/// <summary>Стоимость шага. <see cref="Resource"/> = null означает «источник не назвал валюту» (Q9).</summary>
internal sealed record BuildingCatalogCost(string? Resource, int Amount);

/// <summary>Мгновенная покупка за донат; единица подтверждена подписью «монет» (SB1!M42/C42).</summary>
internal sealed record BuildingCatalogInstantCost(string Resource, int Amount);

/// <summary>Ссылка требования: комната из этого же набора и её уровень.</summary>
internal sealed record BuildingCatalogRequirement(string Building, int Level);

/// <summary>Пояснение к отсутствующему или спорному значению (CONTENT-SCHEMA.md §8.1).</summary>
internal sealed record BuildingCatalogNote(string Path, string Code, string Text);

/// <summary>Локатор элемента: источник, лист и прочитанные ячейки.</summary>
internal sealed record BuildingCatalogLocator(string SourceId, string Sheet, IReadOnlyList<string> Cells);

/// <summary>Элемент набора: комната и уровень, со стоимостью, временем и требованиями.</summary>
internal sealed record BuildingCatalogItem(
    string Id,
    string Type,
    string State,
    string Slug,
    string Name,
    int Level,
    BuildingCatalogLocator Source,
    IReadOnlyList<BuildingCatalogCost> Cost,
    BuildingCatalogInstantCost? InstantCost,
    int? BuildTime,
    IReadOnlyList<BuildingCatalogRequirement> Requirements,
    string? RequirementsText,
    string? UnlocksText,
    IReadOnlyList<BuildingCatalogNote>? Notes,
    IReadOnlyDictionary<string, string>? Provenance)
{
    /// <summary>Пояснения элемента; JSON может не содержать поле.</summary>
    public IReadOnlyList<BuildingCatalogNote> NotesOrEmpty => Notes ?? Array.Empty<BuildingCatalogNote>();

    /// <summary>Происхождение полей; JSON может не содержать поле.</summary>
    public IReadOnlyDictionary<string, string> ProvenanceOrEmpty =>
        Provenance ?? new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Одно замечание каталога. <see cref="Path"/> — путь поля (level, cost.amount, buildTime, …),
/// <see cref="Cell"/> — A1-адрес источника из provenance. Коды — в <see cref="BuildingCatalogCodes"/>.
/// </summary>
internal sealed record BuildingDiagnostic(string Code, string ItemId, string Path, string Cell, string Message)
{
    public override string ToString() =>
        $"{Code} [{ItemId}:{Path}] {Cell}: {Message}";
}

/// <summary>Коды каталога E02-01. Значения стабильны для тестов и отчётов.</summary>
internal static class BuildingCatalogCodes
{
    public const string SchemaInvalid = "SCHEMA_INVALID";
    public const string ContentSetInvalid = "CONTENT_SET_INVALID";
    public const string VersionInvalid = "VERSION_INVALID";
    public const string VersionLabelInvalid = "VERSION_LABEL_INVALID";
    public const string StatusInvalid = "STATUS_INVALID";
    public const string DigestInvalid = "DIGEST_INVALID";
    public const string DigestMismatch = "DIGEST_MISMATCH";
    public const string SourceInvalid = "SOURCE_INVALID";
    public const string SourceUnknown = "SOURCE_UNKNOWN";
    public const string SourceHashMismatch = "SOURCE_HASH_MISMATCH";
    public const string SourceSheetMismatch = "SOURCE_SHEET_MISMATCH";
    public const string IdInvalid = "ID_INVALID";
    public const string IdDuplicate = "ID_DUPLICATE";
    public const string NaturalKeyDuplicate = "NATURAL_KEY_DUPLICATE";
    public const string LevelOutOfRange = "LEVEL_OUT_OF_RANGE";
    public const string ValueInvalid = "VALUE_INVALID";
    public const string RequirementUnresolved = "REQUIREMENT_UNRESOLVED";
    public const string RequirementLevelMismatch = "REQUIREMENT_LEVEL_MISMATCH";
    public const string RequirementCycle = "REQUIREMENT_CYCLE";
    public const string NoteMissing = "NOTE_MISSING";
    public const string ProvenanceInvalid = "PROVENANCE_INVALID";
    public const string UnconfirmedPathsInvalid = "UNCONFIRMED_PATHS_INVALID";
    public const string UnitUnconfirmed = "UNIT_UNCONFIRMED";
    public const string ContentUnavailable = "CONTENT_UNAVAILABLE";
}
