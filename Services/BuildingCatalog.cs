using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AncientServer.Models;

namespace AncientServer.Services;

/// <summary>
/// E02-01: read-only каталог одного строительного шага. Загружается из встроенного
/// `Content/buildings-catalog.v1.json`, проверяется целиком при первом обращении и отдаёт
/// значения ровно из ячеек книги: ничего не пересчитывается, не округляется и не подставляется
/// нулём вместо пустой ячейки.
///
/// Контракт E01 §12.2 для E02-01: команд нет, снимок не создаётся; пустое поле даёт
/// <see cref="BuildingCatalogCodes.ContentUnavailable"/>, неподтверждённая валюта —
/// <see cref="BuildingCatalogCodes.UnitUnconfirmed"/>.
/// </summary>
internal static class BuildingCatalog
{
    public const string FileName = "buildings-catalog.v1.json";
    public const string ContentSetName = "buildings";
    public const string KapishcheOneId = "buildings.building.kapishche-1";
    public const string KapishcheTwoId = "buildings.building.kapishche-2";
    public const int MaxLevel = 35;

    private static readonly Lazy<BuildingCatalogDocument> Loaded =
        new(LoadDocument, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Разобранный и проверенный каталог; ошибка проверки не кэшируется — загрузка падает.</summary>
    internal static BuildingCatalogDocument Document => Loaded.Value;

    /// <summary>Версия контента для снимка операции (E01 §5): `YYYY-MM-DD.N`.</summary>
    public static string ContentVersion => Document.VersionLabel
        ?? throw new InvalidOperationException("buildings catalog has no versionLabel");

    /// <summary>Контрольная сумма файла каталога по CONTENT-SCHEMA.md §5.5.</summary>
    public static string CatalogHash => Document.Digest
        ?? throw new InvalidOperationException("buildings catalog has no digest");

    public static IReadOnlyList<BuildingCatalogItem> Items =>
        Document.Items ?? Array.Empty<BuildingCatalogItem>();

    public static IReadOnlyList<BuildingCatalogSourceEntry> Sources =>
        Document.Sources ?? Array.Empty<BuildingCatalogSourceEntry>();

    public static IReadOnlyList<string> UnconfirmedPaths =>
        Document.UnconfirmedPaths ?? Array.Empty<string>();

    public static bool TryGet(string id, out BuildingCatalogItem item)
    {
        item = Items.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal))!;
        return item is not null;
    }

    public static bool TryGetLevel(string slug, int level, out BuildingCatalogItem item)
    {
        item = Items.FirstOrDefault(candidate =>
            string.Equals(candidate.Slug, slug, StringComparison.Ordinal) && candidate.Level == level)!;
        return item is not null;
    }

    /// <summary>
    /// Шаг стройки для будущего E03. Возвращает false и точный список полей, если начать шаг
    /// нельзя: пустое время → CONTENT_UNAVAILABLE, валюта стоимости не названа → UNIT_UNCONFIRMED.
    /// Ноль вместо отсутствующего значения не подставляется.
    /// </summary>
    public static bool TryGetBuildStep(
        string slug,
        int targetLevel,
        out BuildingCatalogItem item,
        out IReadOnlyList<BuildingDiagnostic> diagnostics)
    {
        var problems = new List<BuildingDiagnostic>();
        diagnostics = problems;

        if (!TryGetLevel(slug, targetLevel, out item))
        {
            problems.Add(new BuildingDiagnostic(
                BuildingCatalogCodes.ContentUnavailable,
                $"{ContentSetName}.building.{slug}-{targetLevel}",
                "id",
                string.Empty,
                $"Шаг {slug} {targetLevel} не входит в каталог {ContentVersion}."));
            return false;
        }

        if (item.Cost is null || item.Cost.Count == 0)
        {
            problems.Add(Unavailable(item, "cost.amount", "Стоимость шага в каталоге отсутствует."));
        }
        else if (item.Cost.Any(entry => entry is null))
        {
            problems.Add(Unavailable(item, "cost.amount", "Пустая запись стоимости."));
        }

        if (item.Cost is not null)
        {
            foreach (var cost in item.Cost.Where(entry => entry is not null && entry.Resource is null))
            {
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.UnitUnconfirmed,
                    item.Id,
                    "cost.amount",
                    Provenance(item, "cost.amount"),
                    $"Значение {cost.Amount} есть, но ресурс в источнике не назван (Q9); валюта не подставляется."));
            }
        }

        if (item.InstantCost is null)
        {
            problems.Add(Unavailable(item, "instantCost.amount",
                "Мгновенная цена (донат) в источнике не задана."));
        }
        else if (item.InstantCost.Amount < 0)
        {
            problems.Add(Invalid(item, "instantCost.amount", "Мгновенная цена не может быть отрицательной."));
        }

        if (item.BuildTime is null)
        {
            problems.Add(Unavailable(item, "buildTime",
                "Время стройки в источнике не задано; null, а не 0 секунд."));
        }
        else if (item.BuildTime < 0)
        {
            problems.Add(Invalid(item, "buildTime", "Время стройки не может быть отрицательным."));
        }

        foreach (var requirement in item.Requirements ?? Array.Empty<BuildingCatalogRequirement>())
        {
            if (!TryGet(requirement.Building, out var required))
            {
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.RequirementUnresolved,
                    item.Id,
                    "requirements",
                    Provenance(item, "requirements"),
                    $"Требование {requirement.Building} не найдено в каталоге."));
                continue;
            }

            if (required.Level != requirement.Level)
            {
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.RequirementLevelMismatch,
                    item.Id,
                    "requirements",
                    Provenance(item, "requirements"),
                    $"Требование {requirement.Building} уровня {requirement.Level}, " +
                    $"в каталоге уровень {required.Level}."));
            }
        }

        return problems.Count == 0;
    }

    /// <summary>A1-адрес или ссылка на решение владельца; пустая строка, если поле не описано.</summary>
    internal static string Provenance(BuildingCatalogItem item, string path) =>
        item.ProvenanceOrEmpty.TryGetValue(path, out string? cell) ? cell : string.Empty;

    private static BuildingDiagnostic Unavailable(BuildingCatalogItem item, string path, string message) =>
        new(BuildingCatalogCodes.ContentUnavailable, item.Id, path, Provenance(item, path), message);

    private static BuildingDiagnostic Invalid(BuildingCatalogItem item, string path, string message) =>
        new(BuildingCatalogCodes.ValueInvalid, item.Id, path, Provenance(item, path), message);

    private const string SourceHashesResource = "AncientServer.Content.source-hashes.v1.json";
    private const string ResourcePrefix = "AncientServer.Content.";

    /// <summary>Строгий JSON: неизвестное поле — ошибка, комментарии и лишние запятые запрещены.</summary>
    internal static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false
    };

    private static BuildingCatalogDocument LoadDocument()
    {
        var assembly = typeof(BuildingCatalog).Assembly;
        byte[] raw;
        using (var stream = assembly.GetManifestResourceStream(ResourcePrefix + FileName)
            ?? throw new InvalidOperationException("Missing embedded buildings catalog: " + FileName))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            raw = buffer.ToArray();
        }

        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            throw new InvalidOperationException("buildings catalog must be UTF-8 without BOM");

        string text = new UTF8Encoding(false, true).GetString(raw);
        if (text.IndexOf('\r') >= 0)
            throw new InvalidOperationException("buildings catalog must use LF line endings");

        BuildingCatalogDocument document = JsonSerializer.Deserialize<BuildingCatalogDocument>(text, SerializerOptions)
            ?? throw new InvalidOperationException("buildings catalog is empty");

        var diagnostics = BuildingCatalogValidator.Validate(document, text, ReadSourceHashes(assembly));
        if (diagnostics.Count > 0)
        {
            throw new InvalidOperationException(
                "buildings catalog is invalid: " + string.Join(" | ", diagnostics.Select(d => d.ToString())));
        }

        return document;
    }

    /// <summary>SHA-256 книг из встроенного `Content/source-hashes.v1.json` (базовое имя → хеш).</summary>
    internal static IReadOnlyDictionary<string, string> ReadSourceHashes(System.Reflection.Assembly assembly)
    {
        using var stream = assembly.GetManifestResourceStream(SourceHashesResource)
            ?? throw new InvalidOperationException("Missing embedded source fingerprints");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().ToDictionary(
            entry => entry.GetProperty("path").GetString() ?? string.Empty,
            entry => entry.GetProperty("sha256").GetString() ?? string.Empty,
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Digest файла каталога по CONTENT-SCHEMA.md §5.5: значение `digest` заменяется 64 нулями,
    /// затем считается SHA-256 от UTF-8 байтов. Ничего в файле не меняется.
    /// </summary>
    internal static string ComputeDigest(string text)
    {
        int key = text.IndexOf("\"digest\"", StringComparison.Ordinal);
        if (key < 0) throw new InvalidOperationException("buildings catalog has no digest field");
        int open = text.IndexOf('"', key + 8);
        int close = open < 0 ? -1 : text.IndexOf('"', open + 1);
        if (open < 0 || close < 0)
            throw new InvalidOperationException("buildings catalog digest is not a string");

        string canonical = string.Concat(
            text.AsSpan(0, open + 1),
            new string('0', 64),
            text.AsSpan(close));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}
