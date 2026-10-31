using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AncientServer.Models;

namespace AncientServer.Services
{
    /// <summary>
    /// D05: сборка пакета городов из результата D04. Присваивает стабильные ID контента
    /// (<c>cities.city.&lt;slug&gt;</c>, CONTENT-SCHEMA.md §4), проверяет их допустимость и
    /// уникальность и считает отпечаток содержимого. В БД ничего не пишет; XLSX только читается.
    /// </summary>
    public static class CityContentBatchBuilder
    {
        /// <summary>Версия формата пакета (см. <see cref="CityContentBatch.SchemaVersion"/>).</summary>
        public const string SchemaVersion = CityContentBatch.SchemaVersion;

        public const string ContentSet = "cities";
        public const string ItemType = "city";
        public const string IdPrefix = ContentSet + "." + ItemType + ".";

        /// <summary>Предел длины ID из CONTENT-SCHEMA.md §4.1.</summary>
        public const int MaxIdLength = 80;

        /// <summary>Предел колонки <c>Cities.Name</c>.</summary>
        public const int MaxNameLength = 100;

        /// <summary>Предел колонки <c>Cities.Buff</c>.</summary>
        public const int MaxBuffLength = 255;

        private static readonly Regex IdPattern = new(
            @"^cities\.city\.[a-z0-9]+(-[a-z0-9]+)*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Транслитерация из CONTENT-SCHEMA.md §4.3 (ключи — строчные буквы).</summary>
        private static readonly Dictionary<char, string> Transliteration = new()
        {
            ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
            ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
            ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
            ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
            ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch",
            ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = string.Empty, ['ы'] = "y",
            ['ь'] = string.Empty, ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
        };

        /// <summary>
        /// Читает книгу, считает её SHA-256 и собирает пакет. Файл открывается только на чтение;
        /// значение SHA-256 попадает в отчёт, чтобы было видно, какой именно файл применяется.
        /// </summary>
        public static CityContentBatch BuildFromFile(string filePath)
        {
            if (filePath is null) throw new ArgumentNullException(nameof(filePath));
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Книга городов не найдена: {filePath}", filePath);

            string sha256;
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }

            var parseResult = CitySheetParser.ParseFile(filePath);
            return Build(parseResult, Path.GetFileName(filePath), sha256);
        }

        /// <summary>Имя → slug по CONTENT-SCHEMA.md §4.3: нижний регистр, транслитерация, дефисы.</summary>
        public static string Slugify(string name)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));

            var raw = new StringBuilder(name.Length * 2);
            foreach (char symbol in name.Trim().ToLowerInvariant())
            {
                if (symbol is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
                {
                    raw.Append(symbol);
                }
                else if (Transliteration.TryGetValue(symbol, out string? latin))
                {
                    raw.Append(latin);
                }
                else
                {
                    raw.Append('-');
                }
            }

            var slug = new StringBuilder(raw.Length);
            foreach (char symbol in raw.ToString())
            {
                if (symbol == '-' && (slug.Length == 0 || slug[^1] == '-'))
                    continue;
                slug.Append(symbol);
            }

            while (slug.Length > 0 && slug[^1] == '-')
                slug.Length--;

            return slug.ToString();
        }

        /// <summary>Стабильный ID контента города: <c>cities.city.&lt;slug&gt;</c>.</summary>
        public static string BuildId(string name) => IdPrefix + Slugify(name);

        /// <summary>
        /// Собирает пакет из результата разбора D04. Ошибки разбора переносятся в пакет целиком:
        /// при любой ошибке пакет невалиден и не применяется (D05).
        /// </summary>
        public static CityContentBatch Build(
            CityImportResult parseResult,
            string sourceFileName,
            string sourceSha256)
        {
            if (parseResult is null) throw new ArgumentNullException(nameof(parseResult));
            if (string.IsNullOrWhiteSpace(sourceFileName))
                throw new ArgumentException("Имя файла источника не задано.", nameof(sourceFileName));
            if (string.IsNullOrWhiteSpace(sourceSha256))
                throw new ArgumentException("SHA-256 источника не задан.", nameof(sourceSha256));

            var errors = new List<CityImportError>(parseResult.Errors);
            var items = new List<CityContentItem>(parseResult.Cities.Count);
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var city in parseResult.Cities)
            {
                if (city.Name.Length > MaxNameLength)
                {
                    errors.Add(new CityImportError(
                        CityContentErrorCodes.NameTooLong,
                        parseResult.SheetName,
                        city.NameCell,
                        $"Название длиной {city.Name.Length} не помещается в колонку Cities.Name ({MaxNameLength})."));
                }

                if (city.Buff.Length > MaxBuffLength)
                {
                    errors.Add(new CityImportError(
                        CityContentErrorCodes.BuffTooLong,
                        parseResult.SheetName,
                        city.BuffCell,
                        $"Бафф длиной {city.Buff.Length} не помещается в колонку Cities.Buff ({MaxBuffLength})."));
                }

                string id = BuildId(city.Name);
                if (!IdPattern.IsMatch(id) || id.Length > MaxIdLength)
                {
                    errors.Add(new CityImportError(
                        CityContentErrorCodes.SlugInvalid,
                        parseResult.SheetName,
                        city.NameCell,
                        $"Название «{city.Name}» не даёт допустимый ID «{id}» (шаблон §4.1, длина ≤ {MaxIdLength})."));
                    continue;
                }

                if (owners.TryGetValue(id, out string? firstCell))
                {
                    // CONTENT-SCHEMA.md §4.2.5: коллизия — ошибка, автоматические суффиксы запрещены.
                    errors.Add(new CityImportError(
                        CityContentErrorCodes.SlugDuplicate,
                        parseResult.SheetName,
                        city.NameCell,
                        $"ID «{id}» уже занят городом из ячейки {firstCell}; пакет не применяется."));
                    continue;
                }

                owners.Add(id, city.NameCell);
                items.Add(new CityContentItem
                {
                    Id = id,
                    SourceId = city.SourceId,
                    Level = city.Level,
                    ContinentId = city.ContinentId,
                    Name = city.Name,
                    Buff = city.Buff,
                    SourceCell = city.NameCell
                });
            }

            if (parseResult.Cities.Count == 0)
            {
                errors.Add(new CityImportError(
                    CityContentErrorCodes.EmptyPackage,
                    parseResult.SheetName,
                    string.Empty,
                    "Пакет не содержит городов: применять нечего."));
            }

            string digest = ComputeDigest(items);
            return new CityContentBatch(
                parseResult.SheetName,
                sourceFileName,
                sourceSha256,
                BuildVersionLabel(digest),
                digest,
                items.AsReadOnly(),
                errors.AsReadOnly());
        }

        /// <summary>Версия содержимого, выводимая из отпечатка (в книге номера версии нет, D01 §5).</summary>
        public static string BuildVersionLabel(string digest)
        {
            if (string.IsNullOrWhiteSpace(digest) || digest.Length < 12)
                throw new ArgumentException("Отпечаток пакета пуст или короче 12 символов.", nameof(digest));

            return $"{ContentSet}-{digest[..12]}";
        }

        /// <summary>
        /// SHA-256 канонического представления: по одному элементу на строку,
        /// <c>id \t sourceId \t level \t continentId \t name \t buff</c>, отсортировано по ID (ordinal).
        /// Порядок строк книги в отпечаток не входит, поэтому переупорядочивание не меняет версию.
        /// </summary>
        public static string ComputeDigest(IEnumerable<CityContentItem> items)
        {
            if (items is null) throw new ArgumentNullException(nameof(items));

            var text = new StringBuilder();
            foreach (var item in items.OrderBy(item => item.Id, StringComparer.Ordinal))
            {
                text.Append(item.Id).Append('\t')
                    .Append(item.SourceId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(item.Level.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(item.ContinentId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(item.Name).Append('\t')
                    .Append(item.Buff).Append('\n');
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))
                .ToLowerInvariant();
        }
    }
}
