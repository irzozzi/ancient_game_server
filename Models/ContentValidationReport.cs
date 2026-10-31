using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AncientServer.Models
{
    /// <summary>
    /// D12: отчёт валидатора. Отдельно показывает «разобрано / проверено / подключено»
    /// по каждому набору и полный digest упакованных наборов; навыки и строительство
    /// остаются в колонке «spec» и не выдаются за импортированные.
    /// </summary>
    public sealed class ContentValidationReport
    {
        public ContentValidationReport(ContentManifest manifest, IReadOnlyList<ContentValidationIssue> issues)
        {
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            Issues = issues ?? throw new ArgumentNullException(nameof(issues));
        }

        public ContentManifest Manifest { get; }

        public IReadOnlyList<ContentValidationIssue> Issues { get; }

        public IReadOnlyList<ContentSetManifest> Sets => Manifest.Sets ?? Array.Empty<ContentSetManifest>();

        public bool IsValid => Issues.All(issue => issue.Severity != ContentValidationSeverity.Error);

        public int ErrorCount => Issues.Count(issue => issue.Severity == ContentValidationSeverity.Error);

        public int WarningCount => Issues.Count(issue => issue.Severity == ContentValidationSeverity.Warning);

        public int InfoCount => Issues.Count(issue => issue.Severity == ContentValidationSeverity.Info);

        /// <summary>Сколько записей дали парсеры упакованных наборов.</summary>
        public int ParsedCount => Sets
            .Where(set => set.Stage != ContentSetStage.Spec)
            .Sum(set => set.ParsedCount);

        /// <summary>Сколько элементов вошло в пакеты (после отбраковки дубликатов ID).</summary>
        public int CheckedCount => Sets
            .Where(set => set.Stage != ContentSetStage.Spec)
            .Sum(set => set.Items?.Count ?? 0);

        /// <summary>
        /// Сколько элементов подключено к БД/импорту. Набор без verified не считается
        /// подключённым, даже если в манифесте ошибочно указана стадия Imported.
        /// </summary>
        public int ImportedCount => Sets
            .Where(set => set.Stage == ContentSetStage.Imported &&
                          set.Status == ContentSetStatus.Verified)
            .Sum(set => set.Items?.Count ?? 0);

        public ContentSetManifest? Find(string contentSet) =>
            Sets.FirstOrDefault(set => string.Equals(set.ContentSet, contentSet, StringComparison.Ordinal));

        public string ToText()
        {
            var builder = new StringBuilder();
            builder.AppendLine(
                $"Пакет контента D12: схема {Manifest.SchemaVersion}, наборов {Sets.Count}.");
            builder.AppendLine("Набор       Разобрано  Проверено  Подключено  Ошибки  Статус  Версия");

            foreach (var set in Sets)
            {
                int errors = Issues.Count(issue =>
                    issue.Severity == ContentValidationSeverity.Error &&
                    string.Equals(issue.ContentSet, set.ContentSet, StringComparison.Ordinal));
                int parsed = set.Stage == ContentSetStage.Spec ? 0 : set.ParsedCount;
                int checkedCount = set.Stage == ContentSetStage.Spec ? 0 : set.Items?.Count ?? 0;
                int imported = set.Stage == ContentSetStage.Imported &&
                               set.Status == ContentSetStatus.Verified
                    ? set.Items?.Count ?? 0
                    : 0;
                string status = set.Stage == ContentSetStage.Spec
                    ? "spec"
                    : set.Status == ContentSetStatus.Verified ? "verified" : "draft";
                string version = string.IsNullOrWhiteSpace(set.VersionLabel) ? "—" : set.VersionLabel;

                builder.AppendLine(
                    $"{Pad(set.ContentSet, 11)} {parsed,10} {checkedCount,10} {imported,10} " +
                    $"{errors,7}  {Pad(status, 7)} {version}");
            }

            builder.AppendLine(
                $"Итог: разобрано {ParsedCount}, проверено {CheckedCount}, подключено {ImportedCount}; " +
                $"ошибок {ErrorCount}, предупреждений {WarningCount}, info {InfoCount}.");

            builder.AppendLine();
            builder.AppendLine("Версии и digest:");
            foreach (var set in Sets)
            {
                if (set.Stage == ContentSetStage.Spec)
                {
                    builder.AppendLine($"  {set.ContentSet}: — (только спецификация)");
                    continue;
                }

                string digestState = DigestVerified(set) ? "digest проверен" : "digest НЕ проверен";
                builder.AppendLine(
                    $"  {set.ContentSet}: версия {set.VersionLabel}, {digestState}, digest {set.Digest}");

                foreach (var source in set.Sources ?? Array.Empty<ContentManifestSource>())
                {
                    builder.AppendLine(
                        $"    источник {source.FileName} / «{source.Sheet}», sha256 {source.Sha256}");
                }
            }

            if (Issues.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("Замечания:");
                foreach (var issue in Issues
                             .OrderByDescending(issue => issue.Severity)
                             .ThenBy(issue => issue.ContentSet, StringComparer.Ordinal)
                             .ThenBy(issue => issue.Code, StringComparer.Ordinal))
                {
                    builder.AppendLine("  " + issue);
                }
            }

            var notes = Sets.Where(set => !string.IsNullOrWhiteSpace(set.Note)).ToList();
            if (notes.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("Примечания:");
                foreach (var set in notes)
                    builder.AppendLine($"  {set.ContentSet}: {set.Note}");
            }

            return builder.ToString();
        }

        public override string ToString() => ToText();

        private bool DigestVerified(ContentSetManifest set)
        {
            if (string.IsNullOrWhiteSpace(set.Digest)) return false;

            return !Issues.Any(issue =>
                string.Equals(issue.ContentSet, set.ContentSet, StringComparison.Ordinal) &&
                (issue.Code == ContentValidationCodes.DigestInvalid ||
                 issue.Code == ContentValidationCodes.DigestMismatch));
        }

        private static string Pad(string value, int width) =>
            value.Length >= width ? value : value.PadRight(width);
    }
}