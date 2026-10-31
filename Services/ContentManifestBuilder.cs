using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AncientServer.Models;
using ExcelDataReader;

namespace AncientServer.Services
{
    /// <summary>
    /// D12: собирает манифест пакета контента из уже реализованных разборов (D04/D05 — города,
    /// D09 — мобы) и отмечает наборы, у которых пока есть только спецификация (D07/D08 —
    /// герои, D10 — навыки, D11 — строительство). Книги только читаются, мир и БД не
    /// запускаются; оригиналы не изменяются.
    /// </summary>
    public static class ContentManifestBuilder
    {
        /// <summary>Версия формата манифеста.</summary>
        public const string SchemaVersion = ContentManifestVersions.SchemaVersion;

        /// <summary>
        /// Строит манифест по двум книгам. Героев, навыков и строительства в пакете нет:
        /// они остаются <see cref="ContentSetStage.Spec"/> и в отчёте не считаются
        /// импортированными.
        /// </summary>
        public static ContentManifest BuildFromFiles(string citiesPath, string mobsPath)
        {
            if (string.IsNullOrWhiteSpace(citiesPath))
                throw new ArgumentException("Путь к книге городов не задан.", nameof(citiesPath));
            if (string.IsNullOrWhiteSpace(mobsPath))
                throw new ArgumentException("Путь к книге мобов не задан.", nameof(mobsPath));

            var sets = new List<ContentSetManifest>
            {
                BuildCities(citiesPath),
                BuildMobs(mobsPath),
                SpecSet(
                    ContentSetNames.Heroes,
                    "D07/D08: расчёты всех 4 классов реализованы. Минимальный каталог H04 встроен в сервер; " +
                    "полный пакет heroes в общий манифест ещё не интегрирован.",
                    Array.Empty<ContentManifestRequirement>()),
                SpecSet(
                    ContentSetNames.Skills,
                    "D10: SKILL-SCHEMA.md; пакет не создан, ownerRef требует heroes/mobs, " +
                    "Q1–Q5 не решены — навыки не импортированы.",
                    new[]
                    {
                        new ContentManifestRequirement
                        {
                            ContentSet = ContentSetNames.Heroes,
                            Version = 1
                        },
                        new ContentManifestRequirement
                        {
                            ContentSet = ContentSetNames.Mobs,
                            Version = 1
                        }
                    }),
                SpecSet(
                    ContentSetNames.Buildings,
                    "D11: BUILDING-DATA-SPEC.md; пакет не создан, Q1–Q12 не решены — " +
                    "строительство не импортировано.",
                    Array.Empty<ContentManifestRequirement>())
            };

            return new ContentManifest
            {
                SchemaVersion = SchemaVersion,
                Sets = sets.AsReadOnly()
            };
        }

        private static ContentSetManifest BuildCities(string path)
        {
            string sha256 = ComputeFileSha256(path);
            var parseResult = CitySheetParser.ParseFile(path);
            var batch = CityContentBatchBuilder.Build(parseResult, Path.GetFileName(path), sha256);

            var items = batch.Items.Select(item => new ContentManifestItem
            {
                Id = item.Id,
                Type = "city",
                NaturalKey = string.Join("|",
                    item.Name.ToLowerInvariant(),
                    item.Level.ToString(CultureInfo.InvariantCulture)),
                DigestLine = string.Join("\t",
                    item.SourceId.ToString(CultureInfo.InvariantCulture),
                    item.Level.ToString(CultureInfo.InvariantCulture),
                    item.ContinentId.ToString(CultureInfo.InvariantCulture),
                    item.Name,
                    item.Buff),
                SourceCell = item.SourceCell
            }).ToList();

            var diagnostics = batch.Errors.Select(error => new ContentManifestDiagnostic
            {
                Code = error.Code,
                Cell = error.Cell,
                Message = error.Message
            }).ToList();

            bool clean = diagnostics.Count == 0 && items.Count > 0;
            return new ContentSetManifest
            {
                ContentSet = ContentSetNames.Cities,
                Stage = clean ? ContentSetStage.Verified : ContentSetStage.Parsed,
                Status = clean ? ContentSetStatus.Verified : ContentSetStatus.Draft,
                ParsedCount = parseResult.Cities.Count,
                Version = 1,
                VersionLabel = batch.VersionLabel,
                Digest = batch.Digest,
                Items = items.AsReadOnly(),
                Sources = new[]
                {
                    new ContentManifestSource
                    {
                        FileName = batch.SourceFileName,
                        Sheet = batch.SheetName,
                        Sha256 = batch.SourceSha256
                    }
                },
                NamedKeys = ReadContinentNames(path),
                Diagnostics = diagnostics.AsReadOnly(),
                Note = clean
                    ? "D04/D05: города разобраны и проверены; digest совпадает с D05; " +
                      "применение к БД проверено только на изолированной тестовой БД."
                    : $"D04/D05: пакет отклонён, ошибок {diagnostics.Count}; " +
                      "реальный пакет в БД не применён (D05 PARTIAL)."
            };
        }

        private static ContentSetManifest BuildMobs(string path)
        {
            string sha256 = ComputeFileSha256(path);
            var result = MobStatsSheetParser.ParseFile(path);
            var items = new List<ContentManifestItem>(result.Records.Count);

            foreach (var record in result.Records)
            {
                string classSlug = ClassSlug(record.MobClass);
                string territory = record.TerritoryKind == MobTerritoryKind.Center
                    ? "center"
                    : "territory-" + record.TerritoryLevel?.ToString(CultureInfo.InvariantCulture);
                string id =
                    $"mobs.mob.{classSlug}-{territory}-camp-" +
                    record.CampLevel.ToString(CultureInfo.InvariantCulture);

                items.Add(new ContentManifestItem
                {
                    Id = id,
                    Type = "mob",
                    NaturalKey = string.Join("|",
                        record.ContinentGroup,
                        territory,
                        record.CampLevel.ToString(CultureInfo.InvariantCulture),
                        classSlug),
                    DigestLine = string.Join("\t",
                        record.ContinentGroup,
                        ((int)record.TerritoryKind).ToString(CultureInfo.InvariantCulture),
                        record.TerritoryLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                        record.CampLevel.ToString(CultureInfo.InvariantCulture),
                        record.MobLevel.ToString(CultureInfo.InvariantCulture),
                        record.MobStars.ToString(CultureInfo.InvariantCulture),
                        ((int)record.MobRarity).ToString(CultureInfo.InvariantCulture),
                        ((int)record.MobClass).ToString(CultureInfo.InvariantCulture),
                        record.Strength.ToString(CultureInfo.InvariantCulture)),
                    SourceCell = record.StrengthCell
                });
            }

            var diagnostics = result.Errors.Select(error => new ContentManifestDiagnostic
            {
                Code = error.Code,
                Cell = error.Cell,
                Message = error.Message
            }).ToList();

            string digest = ContentPackageValidator.ComputeDigest(items);
            var unconfirmed = new[] { "strength" }; // MOB-STATS-SPEC §7: единица не утверждена.
            bool clean = diagnostics.Count == 0 && items.Count > 0 && unconfirmed.Length == 0;

            return new ContentSetManifest
            {
                ContentSet = ContentSetNames.Mobs,
                Stage = clean ? ContentSetStage.Verified : ContentSetStage.Parsed,
                Status = clean ? ContentSetStatus.Verified : ContentSetStatus.Draft,
                ParsedCount = result.Records.Count,
                Version = 1,
                VersionLabel = ContentPackageValidator.BuildVersionLabel(ContentSetNames.Mobs, digest),
                Digest = digest,
                Items = items.AsReadOnly(),
                Sources = new[]
                {
                    new ContentManifestSource
                    {
                        FileName = Path.GetFileName(path),
                        Sheet = result.SheetName,
                        Sha256 = sha256
                    }
                },
                Requires = new[]
                {
                    new ContentManifestRequirement
                    {
                        ContentSet = ContentSetNames.Cities,
                        Version = 1
                    }
                },
                NameReferences = BuildNameReferences(result.Records),
                UnconfirmedPaths = unconfirmed,
                Diagnostics = diagnostics.AsReadOnly(),
                Note = "D09: 240 профилей; strength без утверждённой единицы (unconfirmedPaths); " +
                       "подключение к БД/бою не реализовано (C01/C05)."
            };
        }

        /// <summary>
        /// Группа континента мобов — текст `Матория/Гранивент/…` или `Этелий`. Это ссылка
        /// на названия континентов городов; совпадение проверяется, но не нормализуется
        /// за владельца (CONTENT-SCHEMA.md §7.2).
        /// </summary>
        private static IReadOnlyList<ContentManifestNameReference> BuildNameReferences(
            IReadOnlyList<MobStatsRecord> records)
        {
            var groups = new Dictionary<string, (string Name, int Count, string Cell)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var record in records)
            {
                foreach (string part in record.ContinentGroup.Split(
                             '/', StringSplitOptions.RemoveEmptyEntries))
                {
                    string name = part.Trim();
                    if (name.Length == 0) continue;

                    if (groups.TryGetValue(name, out var existing))
                        groups[name] = (existing.Name, existing.Count + 1, existing.Cell);
                    else
                        groups[name] = (name, 1, record.StrengthCell);
                }
            }

            return groups.Values
                .OrderBy(group => group.Name, StringComparer.Ordinal)
                .Select(group => new ContentManifestNameReference
                {
                    Field = "continentGroup",
                    TargetContentSet = ContentSetNames.Cities,
                    TargetName = group.Name,
                    ItemCount = group.Count,
                    SourceCell = group.Cell
                })
                .ToList();
        }

        /// <summary>
        /// Названия континентов из строки 2 листа «Города версия 2»: U–X и AC. Нужны как
        /// именованные ключи для ссылок мобов; текст в скобках («Матория (Макошь)») — имя
        /// божества, а не часть названия континента.
        /// </summary>
        private static IReadOnlyList<string> ReadContinentNames(string path)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = ExcelReaderFactory.CreateReader(stream);
            using var dataSet = reader.AsDataSet();
            var table = dataSet.Tables.Cast<DataTable>().FirstOrDefault(candidate =>
                string.Equals(candidate.TableName, CitySheetParser.SheetName, StringComparison.Ordinal));

            if (table is null || table.Rows.Count < 2) return Array.Empty<string>();

            var names = new List<string>();
            foreach (int column in new[] { 20, 21, 22, 23, 28 }) // U, V, W, X, AC
            {
                if (column >= table.Columns.Count) continue;

                string? value = table.Rows[1][column]?.ToString();
                if (string.IsNullOrWhiteSpace(value)) continue;

                string name = StripParenthetical(value.Trim());
                if (name.Length > 0 && !names.Any(existing =>
                        string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        private static string StripParenthetical(string value)
        {
            int index = value.IndexOf('(');
            return (index >= 0 ? value[..index] : value).Trim();
        }

        private static ContentSetManifest SpecSet(
            string contentSet,
            string note,
            IReadOnlyList<ContentManifestRequirement> requires)
        {
            return new ContentSetManifest
            {
                ContentSet = contentSet,
                Stage = ContentSetStage.Spec,
                Status = ContentSetStatus.Draft,
                ParsedCount = 0,
                Version = 0,
                VersionLabel = string.Empty,
                Digest = string.Empty,
                Items = Array.Empty<ContentManifestItem>(),
                Sources = Array.Empty<ContentManifestSource>(),
                Requires = requires,
                NameReferences = Array.Empty<ContentManifestNameReference>(),
                NamedKeys = Array.Empty<string>(),
                UnconfirmedPaths = Array.Empty<string>(),
                Diagnostics = Array.Empty<ContentManifestDiagnostic>(),
                Note = note
            };
        }

        private static string ClassSlug(MobClass mobClass) => mobClass switch
        {
            MobClass.Warrior => "warrior",
            MobClass.Hunter => "hunter",
            MobClass.Sorcerer => "sorcerer",
            MobClass.Healer => "healer",
            _ => throw new ArgumentOutOfRangeException(
                nameof(mobClass), mobClass, "Неизвестный класс моба.")
        };

        private static string ComputeFileSha256(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
    }
}