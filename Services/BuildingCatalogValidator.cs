using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AncientServer.Models;

namespace AncientServer.Services;

/// <summary>
/// E02-01: проверка каталога строительного шага до первого использования. Правила — подмножество
/// BUILDING-DATA-SPEC.md §14 (B-01…B-12) и CONTENT-SCHEMA.md §3–§10, достаточное для read-only
/// каталога: оболочка, источники, ID и естественные ключи, точность значений, null≠0, ссылки
/// требований и отсутствие цикла. Баланс не проверяется: цифры берутся из книги как есть.
/// </summary>
internal static class BuildingCatalogValidator
{
    private static readonly Regex IdPattern = new(
        @"^buildings\.building\.[a-z0-9]+(-[a-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex SlugPattern = new(
        @"^[a-z0-9]+(-[a-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Hex64 = new(
        "^[0-9a-f]{64}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DateVersionLabel = new(
        @"^\d{4}-\d{2}-\d{2}\.\d+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ResourceCode = new(
        @"^resource\.[a-z0-9]+(-[a-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ProvenanceCell = new(
        @"^(?<source>[a-z0-9]+(-[a-z0-9]+)*)!(?<cell>[A-Z]{1,3}[1-9][0-9]{0,6})$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CellAddress = new(
        @"^[A-Z]{1,3}[1-9][0-9]{0,6}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Единицы из реестра CONTENT-SCHEMA.md §6.2, используемые каталогом.</summary>
    private static readonly string[] KnownUnits =
    {
        "count", "seconds", "ratio", "resource.platinum", "resource.spirit-energy",
        "resource.donation-coins", "resource.faith", "resource.shards"
    };

    public static IReadOnlyList<BuildingDiagnostic> Validate(
        BuildingCatalogDocument document,
        string rawText,
        IReadOnlyDictionary<string, string>? knownSourceHashes)
    {
        var problems = new List<BuildingDiagnostic>();

        ValidateShell(document, rawText, problems);

        var sources = (document.Sources ?? Array.Empty<BuildingCatalogSourceEntry>())
            .Where(source => source is not null)
            .ToDictionary(source => source.SourceId, StringComparer.Ordinal);
        ValidateSources(sources, knownSourceHashes, problems);

        var items = (document.Items ?? Array.Empty<BuildingCatalogItem>())
            .Where(item => item is not null)
            .ToList();
        ValidateItems(items, sources, document.UnconfirmedPaths, problems);

        return problems;
    }

    private static void ValidateShell(
        BuildingCatalogDocument document,
        string rawText,
        List<BuildingDiagnostic> problems)
    {
        if (!IsCompatibleSchema(document.SchemaVersion))
            problems.Add(Error(BuildingCatalogCodes.SchemaInvalid, string.Empty, "schemaVersion",
                document.SchemaVersion, "Ожидается schemaVersion 1.N (совместимый MAJOR = 1)."));

        if (!string.Equals(document.ContentSet, BuildingCatalog.ContentSetName, StringComparison.Ordinal))
            problems.Add(Error(BuildingCatalogCodes.ContentSetInvalid, string.Empty, "contentSet",
                document.ContentSet, "contentSet обязан быть «buildings»."));

        if (document.Version < 1)
            problems.Add(Error(BuildingCatalogCodes.VersionInvalid, string.Empty, "version",
                document.Version.ToString(CultureInfo.InvariantCulture), "Версия набора должна быть ≥ 1."));

        if (document.VersionLabel is null || !DateVersionLabel.IsMatch(document.VersionLabel))
        {
            problems.Add(Error(BuildingCatalogCodes.VersionLabelInvalid, string.Empty, "versionLabel",
                document.VersionLabel, "versionLabel должен быть в форме YYYY-MM-DD.N."));
        }
        else
        {
            string suffix = document.VersionLabel[(document.VersionLabel.LastIndexOf('.') + 1)..];
            if (!string.Equals(suffix, document.Version.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                problems.Add(Error(BuildingCatalogCodes.VersionLabelInvalid, string.Empty, "versionLabel",
                    document.VersionLabel, "Суффикс versionLabel обязан совпадать с version."));
            }
        }

        bool isDraft = string.Equals(document.Status, "draft", StringComparison.Ordinal);
        bool isVerified = string.Equals(document.Status, "verified", StringComparison.Ordinal);
        if (!isDraft && !isVerified)
            problems.Add(Error(BuildingCatalogCodes.StatusInvalid, string.Empty, "status",
                document.Status, "status обязан быть draft или verified."));

        if (document.GeneratedAt is null)
        {
            if (!isDraft)
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, string.Empty, "generatedAt",
                    null, "generatedAt может быть null только в draft."));
        }
        else if (!DateTimeOffset.TryParse(document.GeneratedAt, CultureInfo.InvariantCulture,
                     DateTimeStyles.RoundtripKind, out _) ||
                 !document.GeneratedAt.EndsWith("Z", StringComparison.Ordinal))
        {
            problems.Add(Error(BuildingCatalogCodes.ValueInvalid, string.Empty, "generatedAt",
                document.GeneratedAt, "generatedAt должен быть ISO-8601 UTC с «Z»."));
        }

        var fieldUnits = document.FieldUnits ?? new Dictionary<string, string>();
        foreach (var pair in fieldUnits)
        {
            if (!KnownUnits.Contains(pair.Value, StringComparer.Ordinal))
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, string.Empty, "fieldUnits." + pair.Key,
                    pair.Value, $"Единица «{pair.Value}» отсутствует в реестре CONTENT-SCHEMA.md §6.2."));
        }

        if ((document.Rounding?.Count ?? 0) > 0)
            problems.Add(Error(BuildingCatalogCodes.ValueInvalid, string.Empty, "rounding",
                null, "Каталог шага не округляет значения: rounding должен быть пустым."));

        foreach (string path in document.UnconfirmedPaths ?? Array.Empty<string>())
        {
            if (!fieldUnits.ContainsKey(path))
                problems.Add(Error(BuildingCatalogCodes.UnconfirmedPathsInvalid, string.Empty,
                    "unconfirmedPaths", path, "Путь неподтверждённого поля отсутствует в fieldUnits."));
        }

        if (isVerified && (document.UnconfirmedPaths?.Count ?? 0) > 0)
            problems.Add(Error(BuildingCatalogCodes.UnconfirmedPathsInvalid, string.Empty,
                "unconfirmedPaths", null, "verified-пакет не может содержать неподтверждённые пути."));

        if (string.IsNullOrEmpty(document.Digest) || !Hex64.IsMatch(document.Digest))
        {
            problems.Add(Error(BuildingCatalogCodes.DigestInvalid, string.Empty, "digest",
                document.Digest, "digest должен быть 64 hex в нижнем регистре."));
            return;
        }

        bool zeroDigest = document.Digest.All(symbol => symbol == '0');
        if (zeroDigest)
        {
            if (!isDraft)
                problems.Add(Error(BuildingCatalogCodes.DigestInvalid, string.Empty, "digest",
                    document.Digest, "Нулевой digest допустим только в draft."));
            return;
        }

        string computed = BuildingCatalog.ComputeDigest(rawText);
        if (!string.Equals(computed, document.Digest, StringComparison.Ordinal))
            problems.Add(Error(BuildingCatalogCodes.DigestMismatch, string.Empty, "digest",
                document.Digest, $"Пересчёт файла дал {computed}."));
    }

    private static bool IsCompatibleSchema(string? schemaVersion)
    {
        if (schemaVersion is null) return false;
        string[] parts = schemaVersion.Split('.');
        return parts.Length == 2 &&
               parts[0] == "1" &&
               int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static void ValidateSources(
        IReadOnlyDictionary<string, BuildingCatalogSourceEntry> sources,
        IReadOnlyDictionary<string, string>? knownSourceHashes,
        List<BuildingDiagnostic> problems)
    {
        if (sources.Count == 0)
            problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources",
                null, "Пакет должен содержать хотя бы один источник."));

        foreach (var source in sources.Values)
        {
            if (source.SourceId is null || !SlugPattern.IsMatch(source.SourceId))
                problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources",
                    source.SourceId, "sourceId должен быть в форме lower-case slug."));
            if (string.IsNullOrWhiteSpace(source.File) ||
                source.File.Contains('/') || source.File.Contains('\\') || source.File.Contains(".."))
                problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources.file",
                    source.File, "file — только базовое имя книги."));
            if (string.IsNullOrWhiteSpace(source.Sheet))
                problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources.sheet",
                    source.Sheet, "Лист источника обязателен."));
            if (source.Sha256 is null || !Hex64.IsMatch(source.Sha256))
                problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources.sha256",
                    source.Sha256, "sha256 должен быть 64 hex в нижнем регистре."));
            if (source.Role is not ("primary" or "supplement"))
                problems.Add(Error(BuildingCatalogCodes.SourceInvalid, string.Empty, "sources.role",
                    source.Role, "role обязан быть primary или supplement."));

            if (knownSourceHashes is null || source.File is null || source.Sha256 is null) continue;
            if (!knownSourceHashes.TryGetValue(source.File, out string? known))
            {
                problems.Add(Error(BuildingCatalogCodes.SourceHashMismatch, string.Empty, "sources.file",
                    source.File, "Книга отсутствует в source-hashes.v1.json."));
            }
            else if (!string.Equals(known, source.Sha256, StringComparison.Ordinal))
            {
                problems.Add(Error(BuildingCatalogCodes.SourceHashMismatch, string.Empty, "sources.sha256",
                    source.Sha256, $"SHA-256 книги «{source.File}» в реестре другой: {known}."));
            }
        }
    }

    private static void ValidateItems(
        IReadOnlyList<BuildingCatalogItem> items,
        IReadOnlyDictionary<string, BuildingCatalogSourceEntry> sources,
        IReadOnlyList<string>? unconfirmedPaths,
        List<BuildingDiagnostic> problems)
    {
        if (items.Count == 0)
            problems.Add(Error(BuildingCatalogCodes.ContentUnavailable, string.Empty, "items",
                null, "Каталог не содержит элементов."));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var naturalKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            string id = item.Id ?? string.Empty;
            string slug = item.Slug ?? string.Empty;

            if (!IdPattern.IsMatch(id) || id.Length > 80)
                problems.Add(Error(BuildingCatalogCodes.IdInvalid, id, "id", id,
                    "ID должен соответствовать buildings.building.<slug>-<level> и быть ≤ 80 символов."));
            if (!ids.Add(id))
                problems.Add(Error(BuildingCatalogCodes.IdDuplicate, id, "id", id, "ID повторяется."));
            if (!naturalKeys.Add($"{slug}|{item.Level}"))
                problems.Add(Error(BuildingCatalogCodes.NaturalKeyDuplicate, id, "slug", slug,
                    "Пара (slug, level) повторяется."));

            if (!string.Equals(item.Type, "building", StringComparison.Ordinal))
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "type", item.Type,
                    "В каталоге шага допустим только type = building."));
            if (item.State is not ("active" or "deprecated"))
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "state", item.State,
                    "state обязан быть active или deprecated."));
            if (!SlugPattern.IsMatch(slug))
                problems.Add(Error(BuildingCatalogCodes.IdInvalid, id, "slug", slug,
                    "slug — только lower-case латиница, цифры и дефис."));
            if (item.Level < 1 || item.Level > BuildingCatalog.MaxLevel)
                problems.Add(Error(BuildingCatalogCodes.LevelOutOfRange, id, "level",
                    item.Level.ToString(CultureInfo.InvariantCulture), "Уровень комнаты — целое 1…35."));
            if (!string.Equals(id, $"buildings.building.{slug}-{item.Level}", StringComparison.Ordinal))
                problems.Add(Error(BuildingCatalogCodes.IdInvalid, id, "id", id,
                    "ID не совпадает с парой slug+level."));

            ValidateLocator(item, sources, problems);
            ValidateValues(item, unconfirmedPaths, problems);
            ValidateProvenance(item, sources, problems);
        }

        ValidateRequirementLinks(items, problems);
    }

    private static void ValidateLocator(
        BuildingCatalogItem item,
        IReadOnlyDictionary<string, BuildingCatalogSourceEntry> sources,
        List<BuildingDiagnostic> problems)
    {
        string id = item.Id ?? string.Empty;
        if (item.Source is null)
        {
            problems.Add(Error(BuildingCatalogCodes.SourceInvalid, id, "source", null,
                "Локатор источника обязателен."));
            return;
        }

        if (!sources.TryGetValue(item.Source.SourceId ?? string.Empty, out var source))
        {
            problems.Add(Error(BuildingCatalogCodes.SourceUnknown, id, "source",
                item.Source.SourceId, "Локатор ссылается на неизвестный sourceId."));
        }
        else if (!string.Equals(source.Sheet, item.Source.Sheet, StringComparison.Ordinal))
        {
            problems.Add(Error(BuildingCatalogCodes.SourceSheetMismatch, id, "source",
                item.Source.Sheet, $"Лист локатора не совпадает с sources[{source.SourceId}].sheet."));
        }

        if (item.Source.Cells is null || item.Source.Cells.Count == 0)
            problems.Add(Error(BuildingCatalogCodes.SourceInvalid, id, "source.cells", null,
                "Локатор должен перечислять прочитанные ячейки."));
        else if (item.Source.Cells.Any(cell => cell is null || !CellAddress.IsMatch(cell)))
            problems.Add(Error(BuildingCatalogCodes.SourceInvalid, id, "source.cells", null,
                "Ячейка локатора должна быть в A1-нотации."));
    }

    private static void ValidateValues(
        BuildingCatalogItem item,
        IReadOnlyList<string>? unconfirmedPaths,
        List<BuildingDiagnostic> problems)
    {
        string id = item.Id ?? string.Empty;
        var notes = item.NotesOrEmpty;

        if (item.Cost is null || item.Cost.Count == 0)
        {
            problems.Add(Error(BuildingCatalogCodes.ContentUnavailable, id, "cost.amount", null,
                "Стоимость шага отсутствует; ноль не подставляется."));
        }
        else
        {
            foreach (var cost in item.Cost)
            {
                if (cost is null)
                {
                    problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "cost.amount", null,
                        "Пустая запись стоимости."));
                    continue;
                }

                if (cost.Amount < 0)
                    problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "cost.amount",
                        cost.Amount.ToString(CultureInfo.InvariantCulture),
                        "Стоимость не может быть отрицательной."));

                if (cost.Resource is null)
                {
                    if (!HasNote(notes, BuildingCatalogCodes.UnitUnconfirmed, "cost.amount"))
                    {
                        problems.Add(Error(BuildingCatalogCodes.NoteMissing, id, "cost.amount", null,
                            "Для стоимости без названного ресурса нужна заметка UNIT_UNCONFIRMED."));
                    }

                    if (unconfirmedPaths is null || !unconfirmedPaths.Contains("cost.amount", StringComparer.Ordinal))
                    {
                        problems.Add(Error(BuildingCatalogCodes.UnconfirmedPathsInvalid, id, "cost.amount", null,
                            "Путь cost.amount обязан быть в unconfirmedPaths."));
                    }
                }
                else if (!ResourceCode.IsMatch(cost.Resource))
                {
                    problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "cost.amount", cost.Resource,
                        "Код ресурса должен быть в форме resource.<slug>."));
                }
            }
        }

        if (item.InstantCost is null)
        {
            RequireNullNote(item, "instantCost.amount", problems);
        }
        else
        {
            if (item.InstantCost.Amount < 0)
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "instantCost.amount",
                    item.InstantCost.Amount.ToString(CultureInfo.InvariantCulture),
                    "Мгновенная цена не может быть отрицательной."));
            if (item.InstantCost.Resource is null || !ResourceCode.IsMatch(item.InstantCost.Resource))
                problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "instantCost.amount",
                    item.InstantCost.Resource, "Код ресурса должен быть в форме resource.<slug>."));
        }

        if (item.BuildTime is null)
        {
            RequireNullNote(item, "buildTime", problems);
        }
        else if (item.BuildTime < 0)
        {
            problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "buildTime",
                item.BuildTime.Value.ToString(CultureInfo.InvariantCulture),
                "Время стройки не может быть отрицательным."));
        }

        // requirementsText/unlocksText необязательны (BUILDING-DATA-SPEC §12): отсутствие
        // свойства означает «не предоставлено» (CONTENT-SCHEMA §8.1), заметка не требуется.

        if (item.Requirements is null)
        {
            problems.Add(Error(BuildingCatalogCodes.ContentUnavailable, id, "requirements", null,
                "Список требований обязателен (пустой список для «ничего не нужно»)."));
        }
        else
        {
            foreach (var requirement in item.Requirements)
            {
                if (requirement is null || string.IsNullOrWhiteSpace(requirement.Building) ||
                    requirement.Level < 1 || requirement.Level > BuildingCatalog.MaxLevel)
                {
                    problems.Add(Error(BuildingCatalogCodes.ValueInvalid, id, "requirements",
                        null, "Требование должно ссылаться на комнату и её уровень 1…35."));
                }
            }
        }
    }

    private static void ValidateProvenance(
        BuildingCatalogItem item,
        IReadOnlyDictionary<string, BuildingCatalogSourceEntry> sources,
        List<BuildingDiagnostic> problems)
    {
        string id = item.Id ?? string.Empty;
        var provenance = item.ProvenanceOrEmpty;

        foreach (string required in new[] { "level", "cost.amount" })
        {
            if (!provenance.ContainsKey(required))
                problems.Add(Error(BuildingCatalogCodes.ProvenanceInvalid, id, required, null,
                    "Происхождение обязательного поля не указано."));
        }

        foreach (var pair in provenance)
        {
            string value = pair.Value ?? string.Empty;
            if (value.StartsWith("decisions:", StringComparison.Ordinal)) continue;

            Match match = ProvenanceCell.Match(value);
            if (!match.Success)
            {
                problems.Add(Error(BuildingCatalogCodes.ProvenanceInvalid, id, pair.Key, value,
                    "Происхождение поля — «sourceId!A1» или «decisions:…»."));
                continue;
            }

            if (!sources.ContainsKey(match.Groups["source"].Value))
                problems.Add(Error(BuildingCatalogCodes.ProvenanceInvalid, id, pair.Key, value,
                    "Происхождение ссылается на неизвестный sourceId."));
        }
    }

    private static void ValidateRequirementLinks(
        IReadOnlyList<BuildingCatalogItem> items,
        List<BuildingDiagnostic> problems)
    {
        var byId = items
            .Where(item => !string.IsNullOrEmpty(item.Id))
            .GroupBy(item => item.Id!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        foreach (var item in byId.Values)
        {
            foreach (var requirement in item.Requirements ?? Array.Empty<BuildingCatalogRequirement>())
            {
                if (requirement is null || requirement.Building is null) continue;
                if (!byId.TryGetValue(requirement.Building, out var required))
                {
                    problems.Add(Error(BuildingCatalogCodes.RequirementUnresolved, item.Id!, "requirements",
                        BuildingCatalog.Provenance(item, "requirements"),
                        $"Требование {requirement.Building} отсутствует в наборе."));
                }
                else if (required.Level != requirement.Level)
                {
                    problems.Add(Error(BuildingCatalogCodes.RequirementLevelMismatch, item.Id!, "requirements",
                        BuildingCatalog.Provenance(item, "requirements"),
                        $"Требование {requirement.Building} уровня {requirement.Level}, " +
                        $"в наборе уровень {required.Level}."));
                }
            }
        }

        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string id)
        {
            state[id] = 1;
            var item = byId[id];
            foreach (var requirement in item.Requirements ?? Array.Empty<BuildingCatalogRequirement>())
            {
                string targetId = requirement?.Building ?? string.Empty;
                if (!byId.ContainsKey(targetId)) continue;

                state.TryGetValue(targetId, out int color);
                if (color == 1)
                {
                    if (reported.Add(targetId))
                    {
                        problems.Add(Error(BuildingCatalogCodes.RequirementCycle, id, "requirements",
                            BuildingCatalog.Provenance(item, "requirements"),
                            $"Цикл требований: {id} → {targetId}."));
                    }
                }
                else if (color == 0)
                {
                    Visit(targetId);
                }
            }

            state[id] = 2;
        }

        foreach (string id in byId.Keys)
        {
            if (!state.TryGetValue(id, out int color) || color == 0) Visit(id);
        }
    }

    private static void RequireNullNote(
        BuildingCatalogItem item,
        string path,
        List<BuildingDiagnostic> problems)
    {
        string[] candidates = path == "instantCost.amount"
            ? new[] { "instantCost", "instantCost.amount" }
            : new[] { path };

        if (candidates.Any(candidate => HasNote(item.NotesOrEmpty, "SOURCE_EMPTY", candidate)))
            return;

        problems.Add(Error(BuildingCatalogCodes.NoteMissing, item.Id ?? string.Empty, path,
            BuildingCatalog.Provenance(item, path),
            "Пустое значение обязано иметь заметку SOURCE_EMPTY; null ≠ 0."));
    }

    private static bool HasNote(
        IReadOnlyList<BuildingCatalogNote> notes,
        string code,
        string path) =>
        notes.Any(note => note is not null &&
                          string.Equals(note.Code, code, StringComparison.Ordinal) &&
                          string.Equals(note.Path, path, StringComparison.Ordinal));

    private static BuildingDiagnostic Error(
        string code, string itemId, string path, string? cell, string message) =>
        new(code, itemId, path, cell ?? string.Empty, message);
}
