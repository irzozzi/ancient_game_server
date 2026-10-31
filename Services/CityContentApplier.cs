using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services
{
    /// <summary>
    /// D05: dry-run и применение пакета городов. Применение идёт только к изолированной
    /// тестовой БД (S12): имя базы с префиксом <c>ancient_game_test</c> и маркер
    /// <c>test_environment_marker</c>. Рабочая БД, appsettings и строка подключения
    /// из конфигурации здесь не читаются.
    ///
    /// Гарантии: <see cref="DryRunAsync"/> ничего не пишет; <see cref="ApplyAsync"/> выполняет
    /// все проверки до первой записи, пишет одной транзакцией, не удаляет города и не меняет
    /// числовые ID, координаты, шахты, мобов, подземелья и поселения существующих объектов.
    /// </summary>
    public sealed class CityContentApplier
    {
        /// <summary>Префикс имени тестовой БД из S12 (<c>TestPostgres.DatabasePrefix</c>).</summary>
        public const string TestDatabasePrefix = "ancient_game_test";

        private static readonly string[] ForbiddenDatabaseFragments = { "prod", "production", "live" };

        private readonly AncientGameContext _context;

        public CityContentApplier(AncientGameContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>
        /// true, если имя базы похоже на изолированную тестовую: префикс ancient_game_test,
        /// без признаков рабочего контура. Только имя; маркер проверяется запросом к БД.
        /// </summary>
        public static bool IsIsolatedTestDatabaseName(string? databaseName)
        {
            if (string.IsNullOrWhiteSpace(databaseName)) return false;
            if (!databaseName.StartsWith(TestDatabasePrefix, StringComparison.Ordinal)) return false;

            return !ForbiddenDatabaseFragments.Any(fragment =>
                databaseName.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Diff без записи. Читает города и континенты, возвращает отчёт версии и изменений.
        /// Ошибки пакета и блокирующие проверки БД попадают в отчёт, запись не выполняется.
        /// </summary>
        public async Task<CityContentReport> DryRunAsync(
            CityContentBatch batch,
            CancellationToken cancellationToken = default)
        {
            if (batch is null) throw new ArgumentNullException(nameof(batch));

            var errors = new List<CityImportError>(batch.Errors);
            var changes = new List<CityContentChange>();

            if (errors.Count == 0)
            {
                var existing = await LoadExistingCitiesAsync(
                    batch.Items.Select(item => item.Id).ToList(),
                    track: false,
                    cancellationToken);

                changes = await BuildChangesAsync(batch, existing, errors, cancellationToken);
            }

            return new CityContentReport(
                batch,
                isDryRun: true,
                isApplied: false,
                errors.AsReadOnly(),
                changes.AsReadOnly());
        }

        /// <summary>
        /// Применяет пакет к изолированной тестовой БД. Если пакет невалиден или проверка БД
        /// нашла блокер, не записывается ничего: отчёт возвращается с ошибками и
        /// <see cref="CityContentReport.IsApplied"/> = false.
        /// </summary>
        public async Task<CityContentReport> ApplyAsync(
            CityContentBatch batch,
            CancellationToken cancellationToken = default)
        {
            if (batch is null) throw new ArgumentNullException(nameof(batch));

            await EnsureIsolatedTestDatabaseAsync(cancellationToken);

            var errors = new List<CityImportError>(batch.Errors);
            if (errors.Count > 0)
            {
                // Плохой пакет отклоняется целиком до открытия транзакции.
                return new CityContentReport(
                    batch, isDryRun: false, isApplied: false, errors.AsReadOnly(),
                    Array.Empty<CityContentChange>());
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            var existingCities = await LoadExistingCitiesAsync(
                batch.Items.Select(item => item.Id).ToList(),
                track: true,
                cancellationToken);

            var changes = await BuildChangesAsync(batch, existingCities, errors, cancellationToken);
            if (errors.Count > 0)
            {
                // Откат: ни одна строка не записана.
                await transaction.RollbackAsync(cancellationToken);
                return new CityContentReport(
                    batch, isDryRun: false, isApplied: false, errors.AsReadOnly(), changes.AsReadOnly());
            }

            var existingById = existingCities
                .Where(city => city.ContentId is not null)
                .ToDictionary(city => city.ContentId!, StringComparer.Ordinal);
            var itemsById = batch.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var added = new List<(CityContentChange Change, City City)>();

            if (changes.Any(change => change.Kind == CityContentChangeKind.Added))
                await AlignCityIdentitySequenceAsync(cancellationToken);

            foreach (var change in changes)
            {
                var item = itemsById[change.Id];
                if (change.Kind == CityContentChangeKind.Added)
                {
                    var city = new City
                    {
                        ContentId = item.Id,
                        ContinentId = item.ContinentId,
                        Level = item.Level,
                        Name = item.Name,
                        Buff = item.Buff
                        // Координаты не заданы книгой: размещение городов — задача генератора
                        // мира, здесь создаётся только запись контента (CenterX/CenterZ = 0).
                    };

                    _context.Cities.Add(city);
                    added.Add((change, city));
                }
                else if (change.Kind == CityContentChangeKind.Updated)
                {
                    var city = existingById[change.Id];
                    city.ContinentId = item.ContinentId;
                    city.Level = item.Level;
                    city.Name = item.Name;
                    city.Buff = item.Buff;
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            foreach (var (change, city) in added)
                change.CityId = city.Id;

            return new CityContentReport(
                batch, isDryRun: false, isApplied: true, errors.AsReadOnly(), changes.AsReadOnly());
        }

        /// <summary>
        /// Читает только города с ContentId из пакета. Города без ContentId (сгенерированный
        /// мир) не попадают в выборку и импортом не затрагиваются.
        /// </summary>
        private async Task<List<City>> LoadExistingCitiesAsync(
            List<string> contentIds,
            bool track,
            CancellationToken cancellationToken)
        {
            var query = _context.Cities.Where(city =>
                city.ContentId != null && contentIds.Contains(city.ContentId));

            if (!track)
                query = query.AsNoTracking();

            return await query.ToListAsync(cancellationToken);
        }

        /// <summary>
        /// Считает diff и заполняет блокирующие ошибки БД: отсутствие континента (внешний ключ)
        /// и несколько городов с одним ContentId. Ничего не пишет.
        /// </summary>
        private async Task<List<CityContentChange>> BuildChangesAsync(
            CityContentBatch batch,
            List<City> existingCities,
            List<CityImportError> errors,
            CancellationToken cancellationToken)
        {
            var existingById = new Dictionary<string, City>(StringComparer.Ordinal);
            foreach (var group in existingCities
                         .Where(city => city.ContentId is not null)
                         .GroupBy(city => city.ContentId!, StringComparer.Ordinal))
            {
                if (group.Count() > 1)
                {
                    errors.Add(new CityImportError(
                        CityContentErrorCodes.ContentIdDuplicate,
                        batch.SheetName,
                        string.Empty,
                        $"В БД {group.Count()} города с ContentId «{group.Key}»; пакет не применяется."));
                    continue;
                }

                existingById[group.Key] = group.First();
            }

            var continentIds = batch.Items
                .Select(item => item.ContinentId)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            var presentContinentIds = await _context.Continents
                .Where(continent => continentIds.Contains(continent.Id))
                .Select(continent => continent.Id)
                .ToListAsync(cancellationToken);

            foreach (int missing in continentIds.Except(presentContinentIds))
            {
                errors.Add(new CityImportError(
                    CityContentErrorCodes.ContinentMissing,
                    batch.SheetName,
                    string.Empty,
                    $"В БД нет континента {missing}: вставка городов нарушила бы внешний ключ " +
                    "Cities.ContinentId, поэтому пакет не применяется."));
            }

            var changes = new List<CityContentChange>(batch.Items.Count);
            foreach (var item in batch.Items)
            {
                if (!existingById.TryGetValue(item.Id, out var city))
                {
                    changes.Add(new CityContentChange(
                        item.Id, item.SourceId, item.Name, CityContentChangeKind.Added, null,
                        Array.Empty<CityContentFieldChange>()));
                    continue;
                }

                var fields = Compare(city, item);
                changes.Add(new CityContentChange(
                    item.Id,
                    item.SourceId,
                    item.Name,
                    fields.Count == 0 ? CityContentChangeKind.Unchanged : CityContentChangeKind.Updated,
                    city.Id,
                    fields));
            }

            return changes;
        }

        /// <summary>
        /// Сдвигает последовательность identity вперёд до MAX(Cities.Id)+1, если генератор мира
        /// (WorldSeeder) вставил города с явными Id и оставил счётчик в начале. Существующие ID
        /// не меняются, счётчик только не откатывается назад (защита от переиспользования).
        /// </summary>
        private async Task AlignCityIdentitySequenceAsync(CancellationToken cancellationToken)
        {
            await _context.Database.ExecuteSqlRawAsync("""
                DO $$
                DECLARE
                    sequence_name text := pg_get_serial_sequence('"Cities"', 'Id');
                    current_value bigint;
                    max_id bigint;
                BEGIN
                    IF sequence_name IS NULL THEN
                        RETURN;
                    END IF;

                    EXECUTE format('SELECT last_value FROM %s', sequence_name) INTO current_value;
                    SELECT COALESCE(MAX("Id"), 0) INTO max_id FROM "Cities";

                    IF max_id + 1 > current_value THEN
                        PERFORM setval(sequence_name, max_id + 1, false);
                    END IF;
                END $$;
                """, cancellationToken);
        }

        private static IReadOnlyList<CityContentFieldChange> Compare(City city, CityContentItem item)
        {
            var fields = new List<CityContentFieldChange>(4);

            if (city.Level != item.Level)
            {
                fields.Add(new CityContentFieldChange(
                    "Level",
                    city.Level.ToString(CultureInfo.InvariantCulture),
                    item.Level.ToString(CultureInfo.InvariantCulture)));
            }

            if (city.ContinentId != item.ContinentId)
            {
                fields.Add(new CityContentFieldChange(
                    "ContinentId",
                    city.ContinentId.ToString(CultureInfo.InvariantCulture),
                    item.ContinentId.ToString(CultureInfo.InvariantCulture)));
            }

            if (!string.Equals(city.Name, item.Name, StringComparison.Ordinal))
                fields.Add(new CityContentFieldChange("Name", city.Name, item.Name));

            if (!string.Equals(city.Buff, item.Buff, StringComparison.Ordinal))
                fields.Add(new CityContentFieldChange("Buff", city.Buff, item.Buff));

            return fields;
        }

        /// <summary>
        /// Проверка контура на стороне БД: имя текущей базы и маркер S12. Без этого применение
        /// к рабочей базе невозможно даже при ошибочной строке подключения.
        /// </summary>
        private async Task EnsureIsolatedTestDatabaseAsync(CancellationToken cancellationToken)
        {
            await _context.Database.OpenConnectionAsync(cancellationToken);

            string? databaseName;
            string? marker;

            var connection = _context.Database.GetDbConnection();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT current_database(),
                           CASE WHEN to_regclass('public.test_environment_marker') IS NULL THEN NULL
                                ELSE (SELECT database_name FROM test_environment_marker WHERE id = 1) END
                    """;

                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException(
                        "D05: не удалось определить текущую базу данных; применение отклонено.");
                }

                databaseName = reader.IsDBNull(0) ? null : reader.GetString(0);
                marker = reader.IsDBNull(1) ? null : reader.GetString(1);
            }

            if (!IsIsolatedTestDatabaseName(databaseName))
            {
                throw new InvalidOperationException(
                    "D05: применение городов разрешено только к изолированной тестовой БД " +
                    $"(имя с префиксом '{TestDatabasePrefix}'), текущая база '{databaseName}'. " +
                    "Рабочие данные и рабочая БД не изменяются.");
            }

            if (!string.Equals(marker, databaseName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"D05: в базе '{databaseName}' нет маркера тестового контура " +
                    "test_environment_marker (S12). Применение отклонено.");
            }
        }
    }
}
