using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AncientServer.Models;

namespace AncientServer.Services
{
    /// <summary>
    /// D12: проверка пакета контента целиком без запуска мира и без БД. Валидатор не читает
    /// книги сам: он получает манифест, собранный <see cref="ContentManifestBuilder"/>, и
    /// проверяет версию, digest, дубликаты ID/естественных ключей, ссылки между наборами,
    /// requires и источники. Числа и элементы не меняются.
    /// </summary>
    public static class ContentPackageValidator
    {
        /// <summary>Предел длины ID из CONTENT-SCHEMA.md §4.1.</summary>
        public const int MaxIdLength = 80;

        private static readonly Regex IdPattern = new(
            @"^[a-z]+\.[a-z]+\.[a-z0-9]+(-[a-z0-9]+)*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex Hex64 = new(
            "^[0-9a-f]{64}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex DateVersionLabel = new(
            @"^\d{4}-\d{2}-\d{2}\.\d+$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// Проверяет манифест и возвращает отчёт с замечаниями. <paramref name="knownSourceHashes"/>
        /// — карта «базовое имя книги → SHA-256» из sources.json; если не задана, сверка
        /// источников ограничивается форматом хеша.
        /// </summary>
        public static ContentValidationReport Validate(
            ContentManifest manifest,
            IReadOnlyDictionary<string, string>? knownSourceHashes = null)
        {
            if (manifest is null) throw new ArgumentNullException(nameof(manifest));

            var issues = new List<ContentValidationIssue>();
            var sets = new Dictionary<string, ContentSetManifest>(StringComparer.Ordinal);

            foreach (var set in manifest.Sets ?? Array.Empty<ContentSetManifest>())
            {
                if (set is null)
                {
                    issues.Add(Error(ContentValidationCodes.SetUnknown, string.Empty, string.Empty,
                        "Пустой набор в манифесте."));
                    continue;
                }

                string contentSet = set.ContentSet ?? string.Empty;
                if (!ContentSetNames.IsKnown(contentSet))
                {
                    issues.Add(Error(ContentValidationCodes.SetUnknown, contentSet,
                        string.Empty, $"Набор «{contentSet}» не входит в список CONTENT-SCHEMA.md §3.2."));
                    continue;
                }

                if (!sets.TryAdd(contentSet, set))
                {
                    issues.Add(Error(ContentValidationCodes.SetDuplicate, contentSet, string.Empty,
                        "Набор указан в манифесте больше одного раза."));
                    continue;
                }

                ValidateSet(set, issues, knownSourceHashes);
            }

            ValidateCrossSet(sets, issues);
            return new ContentValidationReport(manifest, issues.AsReadOnly());
        }

        private static void ValidateSet(
            ContentSetManifest set,
            List<ContentValidationIssue> issues,
            IReadOnlyDictionary<string, string>? knownSourceHashes)
        {
            var items = set.Items ?? Array.Empty<ContentManifestItem>();
            var sources = set.Sources ?? Array.Empty<ContentManifestSource>();
            var unconfirmed = set.UnconfirmedPaths ?? Array.Empty<string>();

            foreach (var diagnostic in set.Diagnostics ?? Array.Empty<ContentManifestDiagnostic>())
            {
                if (diagnostic is null) continue;
                issues.Add(Error(
                    string.IsNullOrWhiteSpace(diagnostic.Code) ? ContentValidationCodes.SetEmpty : diagnostic.Code,
                    set.ContentSet,
                    diagnostic.Cell,
                    diagnostic.Message));
            }

            if (set.Stage == ContentSetStage.Spec)
            {
                ValidateSpecSet(set, items, issues);
                return;
            }

            if (items.Count == 0)
                issues.Add(Error(ContentValidationCodes.SetEmpty, set.ContentSet, string.Empty,
                    "Упакованный набор не содержит элементов."));

            if (set.ParsedCount < items.Count)
                issues.Add(Error(ContentValidationCodes.SetEmpty, set.ContentSet, string.Empty,
                    $"ParsedCount={set.ParsedCount} меньше числа элементов {items.Count}."));

            if (set.Version < 1)
                issues.Add(Error(ContentValidationCodes.VersionMissing, set.ContentSet, string.Empty,
                    "Версия набора должна быть ≥ 1."));

            if (string.IsNullOrWhiteSpace(set.VersionLabel))
                issues.Add(Error(ContentValidationCodes.VersionMissing, set.ContentSet, string.Empty,
                    "Метка версии не задана."));

            if (string.IsNullOrWhiteSpace(set.Digest) || !Hex64.IsMatch(set.Digest))
            {
                issues.Add(Error(ContentValidationCodes.DigestInvalid, set.ContentSet, string.Empty,
                    "Digest должен быть 64 hex в нижнем регистре."));
            }
            else
            {
                string computed = ComputeDigest(items);
                if (!string.Equals(computed, set.Digest, StringComparison.Ordinal))
                {
                    issues.Add(Error(ContentValidationCodes.DigestMismatch, set.ContentSet, string.Empty,
                        $"Пересчитанный digest {computed} не совпадает с заявленным {set.Digest}."));
                }
            }

            ValidateVersionLabel(set, issues);
            ValidateStageAndStatus(set, unconfirmed, issues);

            foreach (string path in unconfirmed)
            {
                issues.Add(Warning(ContentValidationCodes.UnconfirmedPath, set.ContentSet, string.Empty,
                    $"Единица/трактовка «{path}» не подтверждена; пакет остаётся draft."));
            }

            ValidateItems(set, items, issues);
            ValidateSources(set, sources, issues, knownSourceHashes);
        }

        /// <summary>
        /// Спецификация не притворяется пакетом: у неё нет элементов, версии и digest.
        /// Именно так heroes/skills/buildings остаются «только спецификацией» в отчёте.
        /// </summary>
        private static void ValidateSpecSet(
            ContentSetManifest set,
            IReadOnlyList<ContentManifestItem> items,
            List<ContentValidationIssue> issues)
        {
            if (set.Status != ContentSetStatus.Draft)
                issues.Add(Error(ContentValidationCodes.SpecHasItems, set.ContentSet, string.Empty,
                    "Набор-спецификация не может иметь статус verified."));

            if (items.Count > 0)
                issues.Add(Error(ContentValidationCodes.SpecHasItems, set.ContentSet, string.Empty,
                    $"Набор-спецификация содержит {items.Count} элементов; пакет ещё не создан."));

            if (set.ParsedCount != 0 || set.Version != 0 || !string.IsNullOrEmpty(set.VersionLabel) ||
                !string.IsNullOrEmpty(set.Digest))
            {
                issues.Add(Error(ContentValidationCodes.SpecHasItems, set.ContentSet, string.Empty,
                    "Набор-спецификация не должен объявлять ParsedCount, версию или digest."));
            }

            issues.Add(Info(ContentValidationCodes.SetSpecOnly, set.ContentSet, string.Empty,
                string.IsNullOrWhiteSpace(set.Note) ? "Только спецификация; пакета нет." : set.Note));
        }

        private static void ValidateStageAndStatus(
            ContentSetManifest set,
            IReadOnlyList<string> unconfirmed,
            List<ContentValidationIssue> issues)
        {
            if (set.Stage == ContentSetStage.Imported)
            {
                if (set.Status != ContentSetStatus.Verified)
                    issues.Add(Error(ContentValidationCodes.ImportedWithoutVerified, set.ContentSet, string.Empty,
                        "Подключённый набор обязан быть verified."));
                if (unconfirmed.Count > 0)
                    issues.Add(Error(ContentValidationCodes.VerifiedWithUnconfirmed, set.ContentSet, string.Empty,
                        "Подключённый набор не может иметь unconfirmedPaths."));
                return;
            }

            if (set.Stage == ContentSetStage.Verified && set.Status != ContentSetStatus.Verified)
                issues.Add(Error(ContentValidationCodes.StageStatusMismatch, set.ContentSet, string.Empty,
                    "Stage=Verified требует Status=Verified."));

            if (set.Stage == ContentSetStage.Parsed && set.Status != ContentSetStatus.Draft)
                issues.Add(Error(ContentValidationCodes.StageStatusMismatch, set.ContentSet, string.Empty,
                    "Stage=Parsed требует Status=Draft."));

            if (set.Status == ContentSetStatus.Verified && unconfirmed.Count > 0)
                issues.Add(Error(ContentValidationCodes.VerifiedWithUnconfirmed, set.ContentSet, string.Empty,
                    "Статус verified не допускает unconfirmedPaths."));
        }

        /// <summary>
        /// Принимает обе формы метки: <c>&lt;set&gt;-&lt;digest[..12]&gt;</c> (D05/D12,
        /// воспроизводимо) и <c>YYYY-MM-DD.&lt;version&gt;</c> из CONTENT-SCHEMA.md §5.2.
        /// </summary>
        private static void ValidateVersionLabel(ContentSetManifest set, List<ContentValidationIssue> issues)
        {
            string label = set.VersionLabel ?? string.Empty;
            if (string.IsNullOrWhiteSpace(label)) return;

            bool contentDerived = set.Digest is { Length: >= 12 } &&
                                  string.Equals(label, $"{set.ContentSet}-{set.Digest[..12]}",
                                      StringComparison.Ordinal);
            bool dateDerived = DateVersionLabel.IsMatch(label) &&
                               label.EndsWith("." + set.Version.ToString(CultureInfo.InvariantCulture),
                                   StringComparison.Ordinal);

            if (!contentDerived && !dateDerived)
                issues.Add(Error(ContentValidationCodes.VersionLabelInvalid, set.ContentSet, string.Empty,
                    $"Метка версии «{label}» не совпадает ни с «{set.ContentSet}-<digest[..12]>», " +
                    "ни с «YYYY-MM-DD.<version>» (CONTENT-SCHEMA.md §5.2)."));
        }

        private static void ValidateItems(
            ContentSetManifest set,
            IReadOnlyList<ContentManifestItem> items,
            List<ContentValidationIssue> issues)
        {
            var idOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var naturalOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item is null)
                {
                    issues.Add(Error(ContentValidationCodes.IdInvalid, set.ContentSet, string.Empty,
                        "Элемент набора пуст."));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > MaxIdLength ||
                    !IdPattern.IsMatch(item.Id))
                {
                    issues.Add(Error(ContentValidationCodes.IdInvalid, set.ContentSet, item.Id,
                        $"ID «{item.Id}» не соответствует CONTENT-SCHEMA.md §4.1."));
                    continue;
                }

                if (!item.Id.StartsWith(set.ContentSet + ".", StringComparison.Ordinal))
                    issues.Add(Error(ContentValidationCodes.IdInvalid, set.ContentSet, item.Id,
                        $"ID должен начинаться с «{set.ContentSet}.»."));

                if (idOwners.TryGetValue(item.Id, out string? firstCell))
                {
                    issues.Add(Error(ContentValidationCodes.IdDuplicate, set.ContentSet, item.Id,
                        $"ID повторяется: ячейки {firstCell} и {item.SourceCell}."));
                }
                else
                {
                    idOwners.Add(item.Id, item.SourceCell);
                }

                if (string.IsNullOrWhiteSpace(item.NaturalKey)) continue;

                if (naturalOwners.TryGetValue(item.NaturalKey, out string? firstId))
                {
                    issues.Add(Error(ContentValidationCodes.NaturalKeyDuplicate, set.ContentSet, item.Id,
                        $"Естественный ключ «{item.NaturalKey}» уже занят элементом {firstId}."));
                }
                else
                {
                    naturalOwners.Add(item.NaturalKey, item.Id);
                }
            }
        }

        private static void ValidateSources(
            ContentSetManifest set,
            IReadOnlyList<ContentManifestSource> sources,
            List<ContentValidationIssue> issues,
            IReadOnlyDictionary<string, string>? knownSourceHashes)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var source in sources)
            {
                if (source is null || string.IsNullOrWhiteSpace(source.FileName) ||
                    string.IsNullOrWhiteSpace(source.Sheet))
                {
                    issues.Add(Error(ContentValidationCodes.SourceInvalid, set.ContentSet, string.Empty,
                        "Запись источника без файла или листа."));
                    continue;
                }

                if (source.FileName.Contains('/') || source.FileName.Contains('\\') ||
                    source.FileName.Contains(".."))
                {
                    issues.Add(Error(ContentValidationCodes.SourceInvalid, set.ContentSet, string.Empty,
                        $"Имя файла «{source.FileName}» должно быть базовым (CONTENT-SCHEMA.md §3.3)."));
                }

                if (string.IsNullOrWhiteSpace(source.Sha256) || !Hex64.IsMatch(source.Sha256))
                    issues.Add(Error(ContentValidationCodes.SourceInvalid, set.ContentSet, string.Empty,
                        $"SHA-256 источника «{source.FileName}» не 64 hex."));

                if (!keys.Add(source.FileName + "|" + source.Sheet))
                    issues.Add(Error(ContentValidationCodes.SourceInvalid, set.ContentSet, string.Empty,
                        $"Источник «{source.FileName}» / «{source.Sheet}» повторяется."));

                if (knownSourceHashes is not null &&
                    knownSourceHashes.TryGetValue(source.FileName, out string? expected) &&
                    !string.Equals(expected, source.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add(Error(ContentValidationCodes.SourceHashMismatch, set.ContentSet, string.Empty,
                        $"SHA-256 «{source.FileName}» не совпадает с sources.json."));
                }
            }
        }

        private static void ValidateCrossSet(
            Dictionary<string, ContentSetManifest> sets,
            List<ContentValidationIssue> issues)
        {
            // §4.2.4: ID глобально уникален, даже если префиксы наборов разные.
            var globalOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var set in sets.Values)
            {
                foreach (var item in set.Items ?? Array.Empty<ContentManifestItem>())
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.Id)) continue;

                    if (globalOwners.TryGetValue(item.Id, out string? owner))
                    {
                        if (!string.Equals(owner, set.ContentSet, StringComparison.Ordinal))
                            issues.Add(Error(ContentValidationCodes.IdCollision, set.ContentSet, item.Id,
                                $"ID уже объявлен в наборе «{owner}»."));
                    }
                    else
                    {
                        globalOwners.Add(item.Id, set.ContentSet);
                    }
                }
            }

            foreach (var set in sets.Values)
            {
                bool strict = set.Stage >= ContentSetStage.Verified;
                var requires = new List<ContentManifestRequirement>();
                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (var requirement in set.Requires ?? Array.Empty<ContentManifestRequirement>())
                {
                    if (requirement is null || string.IsNullOrWhiteSpace(requirement.ContentSet))
                    {
                        issues.Add(Error(ContentValidationCodes.RequiresMissing, set.ContentSet, string.Empty,
                            "Пустая запись requires."));
                        continue;
                    }

                    if (string.Equals(requirement.ContentSet, set.ContentSet, StringComparison.Ordinal))
                    {
                        issues.Add(Error(ContentValidationCodes.RequiresSelf, set.ContentSet, string.Empty,
                            "Набор не может требовать сам себя."));
                        continue;
                    }

                    if (!seen.Add(requirement.ContentSet))
                    {
                        issues.Add(Error(ContentValidationCodes.RequiresDuplicate, set.ContentSet, string.Empty,
                            $"Зависимость «{requirement.ContentSet}» повторяется."));
                        continue;
                    }

                    if (requirement.Version < 1)
                        issues.Add(Error(ContentValidationCodes.RequiresMissing, set.ContentSet, string.Empty,
                            $"Версия зависимости «{requirement.ContentSet}» должна быть ≥ 1."));

                    requires.Add(requirement);
                }

                foreach (var requirement in requires)
                {
                    if (!ContentSetNames.IsKnown(requirement.ContentSet))
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.RequiresMissing, set.ContentSet,
                            string.Empty, $"Неизвестный набор «{requirement.ContentSet}» в requires."));
                        continue;
                    }

                    if (!sets.TryGetValue(requirement.ContentSet, out var target))
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.RequiresMissing, set.ContentSet,
                            string.Empty, $"Набор «{requirement.ContentSet}» отсутствует в пакете."));
                        continue;
                    }

                    if (target.Version != requirement.Version)
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.RequiresVersionMismatch,
                            set.ContentSet, string.Empty,
                            $"Нужна версия {requirement.Version} набора «{requirement.ContentSet}», " +
                            $"в пакете {target.Version}."));
                    }

                    if (strict && target.Stage < ContentSetStage.Verified)
                    {
                        issues.Add(Error(ContentValidationCodes.RequiresMissing, set.ContentSet, string.Empty,
                            $"Набор «{requirement.ContentSet}» не verified; зависимый пакет не может быть verified."));
                    }
                }

                foreach (var reference in set.NameReferences ?? Array.Empty<ContentManifestNameReference>())
                {
                    if (reference is null || string.IsNullOrWhiteSpace(reference.TargetName)) continue;

                    if (!sets.TryGetValue(reference.TargetContentSet, out var target))
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.LinkUnresolved, set.ContentSet,
                            reference.SourceCell,
                            $"Ссылка «{reference.Field}» → «{reference.TargetName}»: набор " +
                            $"«{reference.TargetContentSet}» отсутствует."));
                        continue;
                    }

                    if (!requires.Any(requirement => string.Equals(
                            requirement.ContentSet, reference.TargetContentSet, StringComparison.Ordinal)))
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.RequiresMissing, set.ContentSet,
                            reference.SourceCell,
                            $"Ссылка на «{reference.TargetContentSet}» без записи в requires."));
                    }

                    var names = new HashSet<string>(
                        (target.NamedKeys ?? Array.Empty<string>()).Select(NormalizeName),
                        StringComparer.Ordinal);

                    if (!names.Contains(NormalizeName(reference.TargetName)))
                    {
                        issues.Add(Strict(strict, ContentValidationCodes.LinkUnresolved, set.ContentSet,
                            reference.SourceCell,
                            $"«{reference.TargetName}» не найдено в «{reference.TargetContentSet}» " +
                            $"({reference.ItemCount} элементов ссылаются на это имя)."));
                    }
                }
            }
        }

        /// <summary>
        /// SHA-256 канонического представления: элементы сортируются по ID, каждая строка —
        /// <c>id \t DigestLine \n</c>. Порядок в книге в digest не входит.
        /// </summary>
        public static string ComputeDigest(IEnumerable<ContentManifestItem> items)
        {
            if (items is null) throw new ArgumentNullException(nameof(items));

            var builder = new StringBuilder();
            foreach (var item in items.OrderBy(item => item.Id, StringComparer.Ordinal))
            {
                if (item is null)
                    throw new ArgumentException("Список элементов содержит null.", nameof(items));

                builder.Append(item.Id).Append('\t')
                    .Append(item.DigestLine ?? string.Empty).Append('\n');
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
                .ToLowerInvariant();
        }

        /// <summary>Метка версии D12: <c>&lt;set&gt;-&lt;digest[..12]&gt;</c>.</summary>
        public static string BuildVersionLabel(string contentSet, string digest)
        {
            if (string.IsNullOrWhiteSpace(contentSet))
                throw new ArgumentException("Имя набора не задано.", nameof(contentSet));
            if (string.IsNullOrWhiteSpace(digest) || digest.Length < 12)
                throw new ArgumentException("Digest пуст или короче 12 символов.", nameof(digest));

            return $"{contentSet}-{digest[..12]}";
        }

        private static string NormalizeName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var builder = new StringBuilder(value.Length);
            bool pendingSpace = false;
            foreach (char symbol in value.Trim())
            {
                if (char.IsWhiteSpace(symbol))
                {
                    pendingSpace = true;
                    continue;
                }

                if (pendingSpace && builder.Length > 0) builder.Append(' ');
                pendingSpace = false;
                builder.Append(char.ToLowerInvariant(symbol));
            }

            return builder.ToString();
        }

        private static ContentValidationIssue Error(string code, string contentSet, string itemId, string message) =>
            new(code, ContentValidationSeverity.Error, contentSet, itemId, message);

        private static ContentValidationIssue Warning(string code, string contentSet, string itemId, string message) =>
            new(code, ContentValidationSeverity.Warning, contentSet, itemId, message);

        private static ContentValidationIssue Info(string code, string contentSet, string itemId, string message) =>
            new(code, ContentValidationSeverity.Info, contentSet, itemId, message);

        private static ContentValidationIssue Strict(
            bool strict, string code, string contentSet, string itemId, string message) =>
            strict ? Error(code, contentSet, itemId, message) : Warning(code, contentSet, itemId, message);
    }
}
