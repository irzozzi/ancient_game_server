using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AncientServer.Models
{
    /// <summary>
    /// D05: один город пакета применения — результат D04 плюс стабильный ID контента.
    /// ID не зависит от строки книги и не меняется при переименовании (CONTENT-SCHEMA.md §4.2).
    /// Числовой <see cref="SourceId"/> из колонки T («№») хранится отдельно и не подменяет ID.
    /// </summary>
    public sealed class CityContentItem
    {
        /// <summary>Стабильный ID вида <c>cities.city.&lt;slug&gt;</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Номер источника из колонки T (1–120), общий для четырёх городов строки.</summary>
        public int SourceId { get; init; }

        /// <summary>Уровень города 1–5.</summary>
        public int Level { get; init; }

        /// <summary>Континент 1–4 по колонкам U, V, W, X.</summary>
        public int ContinentId { get; init; }

        /// <summary>Название как в источнике (внешние пробелы обрезаны).</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Текст баффа как в источнике, включая двойные пробелы (CITY-IMPORT-MAP.md §9.5).</summary>
        public string Buff { get; init; } = string.Empty;

        /// <summary>A1-адрес ячейки названия (например, U3) — для отчёта и ошибок.</summary>
        public string SourceCell { get; init; } = string.Empty;
    }

    /// <summary>Коды ошибок пакета городов и применения (D05). Стабильны для тестов и отчётов.</summary>
    public static class CityContentErrorCodes
    {
        /// <summary>Имя не даёт допустимый slug (пустой, слишком длинный, не проходит §4.1).</summary>
        public const string SlugInvalid = "SLUG_INVALID";

        /// <summary>Два разных города дают один ID; автоматические суффиксы запрещены (§4.2.5).</summary>
        public const string SlugDuplicate = "SLUG_DUPLICATE";

        /// <summary>Название длиннее колонки <c>Cities.Name</c> (100).</summary>
        public const string NameTooLong = "NAME_TOO_LONG";

        /// <summary>Бафф длиннее колонки <c>Cities.Buff</c> (255).</summary>
        public const string BuffTooLong = "BUFF_TOO_LONG";

        /// <summary>Пакет без городов применять нечего; это признак ошибки, а не пустой импорт.</summary>
        public const string EmptyPackage = "EMPTY_PACKAGE";

        /// <summary>Континента из пакета нет в БД: вставка нарушила бы внешний ключ.</summary>
        public const string ContinentMissing = "CONTINENT_MISSING";

        /// <summary>В БД больше одного города с одним ContentId — пакет не применяется.</summary>
        public const string ContentIdDuplicate = "CONTENT_ID_DUPLICATE";
    }

    /// <summary>
    /// D05: пакет городов, собранный из результата D04. Это не JSON-пакет CONTENT-SCHEMA.md §3
    /// (полная оболочка с requires/fieldUnits — задача D12), а минимальная единица применения:
    /// записи, источник (файл + лист + SHA-256) и отпечаток содержимого.
    /// </summary>
    public sealed class CityContentBatch
    {
        /// <summary>Версия формата пакета (CONTENT-SCHEMA.md §5); выводится в отчёте.</summary>
        public const string SchemaVersion = "1.0";

        public CityContentBatch(
            string sheetName,
            string sourceFileName,
            string sourceSha256,
            string versionLabel,
            string digest,
            IReadOnlyList<CityContentItem> items,
            IReadOnlyList<CityImportError> errors)
        {
            SheetName = sheetName ?? throw new ArgumentNullException(nameof(sheetName));
            SourceFileName = sourceFileName ?? throw new ArgumentNullException(nameof(sourceFileName));
            SourceSha256 = sourceSha256 ?? throw new ArgumentNullException(nameof(sourceSha256));
            VersionLabel = versionLabel ?? throw new ArgumentNullException(nameof(versionLabel));
            Digest = digest ?? throw new ArgumentNullException(nameof(digest));
            Items = items ?? throw new ArgumentNullException(nameof(items));
            Errors = errors ?? throw new ArgumentNullException(nameof(errors));
        }

        /// <summary>Лист источника, «Города версия 2».</summary>
        public string SheetName { get; }

        /// <summary>Имя файла книги без пути.</summary>
        public string SourceFileName { get; }

        /// <summary>SHA-256 книги (совпадает с sources.json для подтверждённого оригинала).</summary>
        public string SourceSha256 { get; }

        /// <summary>
        /// Версия содержимого «cities-&lt;12 hex&gt;». В книге своего номера версии нет (D01 §5),
        /// поэтому версия выводится из отпечатка содержимого, а не из даты: так повторный импорт
        /// той же книги даёт ту же версию и ту же идемпотентную операцию.
        /// </summary>
        public string VersionLabel { get; }

        /// <summary>SHA-256 канонического представления элементов (см. CityContentBatchBuilder).</summary>
        public string Digest { get; }

        public IReadOnlyList<CityContentItem> Items { get; }

        /// <summary>Ошибки разбора D04 и проверок пакета; при непустом списке пакет не применяется.</summary>
        public IReadOnlyList<CityImportError> Errors { get; }

        public bool IsValid => Errors.Count == 0;
    }

    public enum CityContentChangeKind
    {
        /// <summary>Города с таким ContentId в БД нет.</summary>
        Added,

        /// <summary>Город есть; поля уровня/континента/названия/баффа отличаются.</summary>
        Updated,

        /// <summary>Город есть и совпадает с пакетом — повторный импорт ничего не пишет.</summary>
        Unchanged
    }

    /// <summary>Изменение одного поля существующего города; ID и координаты не меняются.</summary>
    public sealed class CityContentFieldChange
    {
        public CityContentFieldChange(string field, string? from, string? to)
        {
            Field = field;
            From = from;
            To = to;
        }

        public string Field { get; }
        public string? From { get; }
        public string? To { get; }

        public override string ToString() => $"{Field}: «{From}» → «{To}»";
    }

    /// <summary>Одна строка diff: что произойдёт (dry-run) или что произошло (применение).</summary>
    public sealed class CityContentChange
    {
        public CityContentChange(
            string id,
            int sourceId,
            string name,
            CityContentChangeKind kind,
            int? cityId,
            IReadOnlyList<CityContentFieldChange> fields)
        {
            Id = id;
            SourceId = sourceId;
            Name = name;
            Kind = kind;
            CityId = cityId;
            Fields = fields;
        }

        public string Id { get; }
        public int SourceId { get; }
        public string Name { get; }
        public CityContentChangeKind Kind { get; }

        /// <summary>
        /// ID игрового объекта (<c>Cities.Id</c>). Для существующего города — его текущий ID,
        /// который импорт не меняет; для добавленного заполняется после записи.
        /// </summary>
        public int? CityId { get; internal set; }

        public IReadOnlyList<CityContentFieldChange> Fields { get; }
    }

    /// <summary>
    /// D05: отчёт версии и изменений. Возвращается и для dry-run (без записи),
    /// и для применения; <see cref="IsDryRun"/> различает режимы.
    /// </summary>
    public sealed class CityContentReport
    {
        public CityContentReport(
            CityContentBatch batch,
            bool isDryRun,
            bool isApplied,
            IReadOnlyList<CityImportError> errors,
            IReadOnlyList<CityContentChange> changes)
        {
            Batch = batch ?? throw new ArgumentNullException(nameof(batch));
            IsDryRun = isDryRun;
            IsApplied = isApplied;
            Errors = errors ?? throw new ArgumentNullException(nameof(errors));
            Changes = changes ?? throw new ArgumentNullException(nameof(changes));
        }

        public CityContentBatch Batch { get; }

        public string SheetName => Batch.SheetName;
        public string SourceFileName => Batch.SourceFileName;
        public string SourceSha256 => Batch.SourceSha256;
        public string VersionLabel => Batch.VersionLabel;
        public string Digest => Batch.Digest;

        /// <summary>true — diff без записи в БД.</summary>
        public bool IsDryRun { get; }

        /// <summary>true — изменения записаны и транзакция зафиксирована.</summary>
        public bool IsApplied { get; }

        /// <summary>Ошибки пакета и блокирующие проверки БД; при непустом списке записи не было.</summary>
        public IReadOnlyList<CityImportError> Errors { get; }

        /// <summary>true — пакет можно применить (ошибок и блокеров нет).</summary>
        public bool IsApplicable => Errors.Count == 0;

        public IReadOnlyList<CityContentChange> Changes { get; }

        public int AddedCount => Changes.Count(change => change.Kind == CityContentChangeKind.Added);
        public int UpdatedCount => Changes.Count(change => change.Kind == CityContentChangeKind.Updated);
        public int UnchangedCount => Changes.Count(change => change.Kind == CityContentChangeKind.Unchanged);

        /// <summary>Текстовый отчёт версии и изменений для оператора и логов.</summary>
        public string ToText(int maxChanges = 50)
        {
            if (maxChanges < 0) throw new ArgumentOutOfRangeException(nameof(maxChanges));

            var builder = new StringBuilder();
            builder.AppendLine(
                $"Города: версия {VersionLabel}, формат {CityContentBatch.SchemaVersion}, " +
                $"пакет {Batch.Items.Count} элементов, лист «{SheetName}».");
            builder.AppendLine($"Источник: {SourceFileName}, sha256 {SourceSha256}.");
            builder.AppendLine($"Отпечаток содержимого: {Digest}.");
            builder.AppendLine(IsDryRun
                ? "Режим: dry-run, БД не изменялась."
                : IsApplied
                    ? "Режим: применение, транзакция зафиксирована."
                    : "Режим: применение отклонено, БД не изменялась.");
            builder.AppendLine(
                $"Добавлено: {AddedCount}, обновлено: {UpdatedCount}, без изменений: {UnchangedCount}.");

            int changed = Changes.Count(change => change.Kind != CityContentChangeKind.Unchanged);
            int shown = 0;
            foreach (var change in Changes)
            {
                if (change.Kind == CityContentChangeKind.Unchanged) continue;
                if (shown >= maxChanges)
                {
                    builder.AppendLine($"… ещё изменений: {changed - shown}.");
                    break;
                }

                string marker = change.Kind == CityContentChangeKind.Added ? "+" : "~";
                string cityId = change.CityId is int id
                    ? $"Cities.Id={id.ToString(CultureInfo.InvariantCulture)}"
                    : "новый объект";
                string fields = change.Fields.Count == 0
                    ? string.Empty
                    : " — " + string.Join("; ", change.Fields.Select(field => field.ToString()));
                builder.AppendLine(
                    $"{marker} {change.Id} [{change.SourceId.ToString(CultureInfo.InvariantCulture)}] " +
                    $"«{change.Name}» ({cityId}){fields}");
                shown++;
            }

            if (Errors.Count > 0)
            {
                builder.AppendLine($"Ошибки ({Errors.Count}):");
                foreach (var error in Errors)
                    builder.AppendLine($"  {error}");
            }

            return builder.ToString();
        }

        public override string ToString() => ToText();
    }
}
