using System;
using System.Collections.Generic;

namespace AncientServer.Models
{
    /// <summary>
    /// D12: имена наборов контента из CONTENT-SCHEMA.md §3.2. Новый набор добавляется
    /// только с MINOR-версией схемы; здесь список фиксирован, чтобы опечатка не стала
    /// «новым набором».
    /// </summary>
    public static class ContentSetNames
    {
        public const string Cities = "cities";
        public const string Heroes = "heroes";
        public const string Mobs = "mobs";
        public const string Skills = "skills";
        public const string Buildings = "buildings";

        public static readonly IReadOnlyList<string> All = new[]
        {
            Cities, Heroes, Mobs, Skills, Buildings
        };

        public static bool IsKnown(string? contentSet) => contentSet switch
        {
            Cities or Heroes or Mobs or Skills or Buildings => true,
            _ => false
        };
    }

    /// <summary>
    /// D12: стадия набора. Отчёт обязан показывать их раздельно (задача D12):
    /// <see cref="Spec"/> — только спецификация, пакета нет; <see cref="Parsed"/> — разобран;
    /// <see cref="Verified"/> — проверен; <see cref="Imported"/> — подключён.
    /// </summary>
    public enum ContentSetStage
    {
        /// <summary>Есть только документ/код без пакета; импортированным не считается.</summary>
        Spec = 0,

        /// <summary>Пакет разобран, но не проверен или имеет блокирующие замечания.</summary>
        Parsed = 1,

        /// <summary>Пакет проверен: версия, digest, ссылки и дубликаты в порядке.</summary>
        Verified = 2,

        /// <summary>Проверенный пакет подключён к БД/импорту.</summary>
        Imported = 3
    }

    /// <summary>Статус пакета по CONTENT-SCHEMA.md §5.4.</summary>
    public enum ContentSetStatus
    {
        /// <summary>Черновик: данные могут быть неполными.</summary>
        Draft = 0,

        /// <summary>Проверенный пакет без ошибок и неподтверждённых путей.</summary>
        Verified = 1
    }

    /// <summary>
    /// Один элемент пакета в представлении валидатора. <see cref="DigestLine"/> — каноническая
    /// строка полей без ID; вместе с <see cref="Id"/> она входит в digest пакета.
    /// </summary>
    public sealed class ContentManifestItem
    {
        /// <summary>Стабильный ID по CONTENT-SCHEMA.md §4.1.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Тип элемента: city, mob, hero, skill, building, production.</summary>
        public string Type { get; init; } = string.Empty;

        /// <summary>Естественный ключ набора (V-15); внутри набора обязан быть уникальным.</summary>
        public string NaturalKey { get; init; } = string.Empty;

        /// <summary>Канонические поля элемента для digest; разделитель — табуляция.</summary>
        public string DigestLine { get; init; } = string.Empty;

        /// <summary>A1-адрес источника; нужен для отчёта об ошибке, в digest не входит.</summary>
        public string SourceCell { get; init; } = string.Empty;
    }

    /// <summary>Источник пакета: базовое имя книги, лист и SHA-256 файла (CONTENT-SCHEMA §3.3).</summary>
    public sealed class ContentManifestSource
    {
        public string FileName { get; init; } = string.Empty;

        public string Sheet { get; init; } = string.Empty;

        public string Sha256 { get; init; } = string.Empty;
    }

    /// <summary>Зависимость набора с точной версией (CONTENT-SCHEMA §7.3).</summary>
    public sealed class ContentManifestRequirement
    {
        public string ContentSet { get; init; } = string.Empty;

        public int Version { get; init; }
    }

    /// <summary>
    /// Именованная ссылка набора на сущность другого набора (например, группа континента
    /// мобов на название континента городов). Разрешается по <see cref="ContentSetManifest.NamedKeys"/>.
    /// </summary>
    public sealed class ContentManifestNameReference
    {
        public string Field { get; init; } = string.Empty;

        public string TargetContentSet { get; init; } = string.Empty;

        public string TargetName { get; init; } = string.Empty;

        /// <summary>Сколько элементов набора ссылаются на это имя.</summary>
        public int ItemCount { get; init; }

        /// <summary>A1-адрес первого элемента, где встретилось имя.</summary>
        public string SourceCell { get; init; } = string.Empty;
    }

    /// <summary>Ошибка разбора/сборки, перенесённая в манифест без потери кода и ячейки.</summary>
    public sealed class ContentManifestDiagnostic
    {
        public string Code { get; init; } = string.Empty;

        public string Cell { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    /// D12: паспорт одного набора. Для спецификации (heroes/skills/buildings) элементы,
    /// версия и digest пусты — набор не выдаёт себя за импортированный.
    /// </summary>
    public sealed class ContentSetManifest
    {
        public string ContentSet { get; init; } = string.Empty;

        public ContentSetStage Stage { get; init; }

        public ContentSetStatus Status { get; init; }

        /// <summary>Сколько записей дал парсер (до отбраковки дубликатов ID).</summary>
        public int ParsedCount { get; init; }

        /// <summary>Целое ≥ 1 для упакованного набора; 0 для спецификации.</summary>
        public int Version { get; init; }

        /// <summary>Метка версии; для D12 — <c>&lt;set&gt;-&lt;digest[..12]&gt;</c>.</summary>
        public string VersionLabel { get; init; } = string.Empty;

        /// <summary>SHA-256 канонического представления элементов (проверяется пересчётом).</summary>
        public string Digest { get; init; } = string.Empty;

        public IReadOnlyList<ContentManifestItem> Items { get; init; } = Array.Empty<ContentManifestItem>();

        public IReadOnlyList<ContentManifestSource> Sources { get; init; } = Array.Empty<ContentManifestSource>();

        public IReadOnlyList<ContentManifestRequirement> Requires { get; init; } = Array.Empty<ContentManifestRequirement>();

        public IReadOnlyList<ContentManifestNameReference> NameReferences { get; init; } =
            Array.Empty<ContentManifestNameReference>();

        /// <summary>Имена сущностей набора, на которые можно ссылаться (например, континенты).</summary>
        public IReadOnlyList<string> NamedKeys { get; init; } = Array.Empty<string>();

        /// <summary>Поля с неподтверждённой единицей/трактовкой; verified их не допускает.</summary>
        public IReadOnlyList<string> UnconfirmedPaths { get; init; } = Array.Empty<string>();

        /// <summary>Ошибки разбора и сборки пакета; при непустом списке набор не verified.</summary>
        public IReadOnlyList<ContentManifestDiagnostic> Diagnostics { get; init; } =
            Array.Empty<ContentManifestDiagnostic>();

        /// <summary>Короткое пояснение стадии для отчёта.</summary>
        public string Note { get; init; } = string.Empty;
    }

    /// <summary>D12: манифест пакета контента. Читается без запуска мира и без БД.</summary>
    public sealed class ContentManifest
    {
        public string SchemaVersion { get; init; } = ContentManifestVersions.SchemaVersion;

        public IReadOnlyList<ContentSetManifest> Sets { get; init; } = Array.Empty<ContentSetManifest>();
    }

    /// <summary>Версия формата манифеста; совпадает с CONTENT-SCHEMA.md §5.1.</summary>
    public static class ContentManifestVersions
    {
        public const string SchemaVersion = "1.0";
    }

    public enum ContentValidationSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    /// <summary>Одно замечание валидатора с набором, элементом и ячейкой источника.</summary>
    public sealed class ContentValidationIssue
    {
        public ContentValidationIssue(
            string code,
            ContentValidationSeverity severity,
            string contentSet,
            string itemId,
            string message)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Severity = severity;
            ContentSet = contentSet ?? string.Empty;
            ItemId = itemId ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public string Code { get; }

        public ContentValidationSeverity Severity { get; }

        public string ContentSet { get; }

        /// <summary>ID элемента или A1-адрес источника; пустая строка для набора целиком.</summary>
        public string ItemId { get; }

        public string Message { get; }

        public override string ToString()
        {
            string where = ItemId.Length == 0 ? ContentSet : $"{ContentSet}:{ItemId}";
            return $"{Severity.ToString().ToUpperInvariant()} {Code} [{where}]: {Message}";
        }
    }

    /// <summary>Коды замечаний D12. Стабильны для тестов и отчётов.</summary>
    public static class ContentValidationCodes
    {
        public const string SetUnknown = "SET_UNKNOWN";
        public const string SetDuplicate = "SET_DUPLICATE";
        public const string SetSpecOnly = "SET_SPEC_ONLY";
        public const string SetEmpty = "SET_EMPTY";
        public const string SpecHasItems = "SPEC_HAS_ITEMS";
        public const string VersionMissing = "VERSION_MISSING";
        public const string VersionLabelInvalid = "VERSION_LABEL_INVALID";
        public const string DigestInvalid = "DIGEST_INVALID";
        public const string DigestMismatch = "DIGEST_MISMATCH";
        public const string IdInvalid = "ID_INVALID";
        public const string IdDuplicate = "ID_DUPLICATE";
        public const string IdCollision = "ID_COLLISION";
        public const string NaturalKeyDuplicate = "NATURAL_KEY_DUPLICATE";
        public const string SourceInvalid = "SOURCE_INVALID";
        public const string SourceHashMismatch = "SOURCE_HASH_MISMATCH";
        public const string RequiresSelf = "REQUIRES_SELF";
        public const string RequiresDuplicate = "REQUIRES_DUPLICATE";
        public const string RequiresMissing = "REQUIRES_MISSING";
        public const string RequiresVersionMismatch = "REQUIRES_VERSION_MISMATCH";
        public const string LinkUnresolved = "LINK_UNRESOLVED";
        public const string UnconfirmedPath = "UNCONFIRMED_PATH";
        public const string VerifiedWithUnconfirmed = "VERIFIED_WITH_UNCONFIRMED";
        public const string ImportedWithoutVerified = "IMPORTED_WITHOUT_VERIFIED";
        public const string StageStatusMismatch = "STAGE_STATUS_MISMATCH";
    }
}
