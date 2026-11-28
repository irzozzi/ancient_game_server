using System.Globalization;
using AncientServer.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// S12: общий контур интеграционных тестов. Перед схемой и данными проверяет,
/// что подключение действительно тестовое (loopback, имя ancient_game_test*),
/// что сервер сообщает ожидаемое имя базы и что в базе есть маркер тестового контура.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string CollectionName = "PostgresTestDatabase";

    private NpgsqlDataSource _dataSource = null!;
    private NpgsqlConnection? _suiteLease;
    private DbContextOptions<AncientGameContext> _options = null!;

    public string ConnectionString { get; private set; } = string.Empty;
    public string DatabaseName { get; private set; } = string.Empty;
    public string ServerVersion { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        ConnectionString = TestPostgres.ResolveConnectionString();
        DatabaseName = new NpgsqlConnectionStringBuilder(ConnectionString).Database
            ?? throw new InvalidOperationException("В строке подключения нет Database.");

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(ConnectionString);
        dataSourceBuilder.EnableDynamicJson();
        _dataSource = dataSourceBuilder.Build();
        _options = new DbContextOptionsBuilder<AncientGameContext>()
            .UseNpgsql(_dataSource)
            .Options;

        var currentDatabase = await ScalarAsync("SELECT current_database()");
        if (!string.Equals(currentDatabase, DatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Сервер сообщает базу '{currentDatabase}', а в строке подключения '{DatabaseName}'.");
        }

        ServerVersion = await ScalarAsync("SELECT version()") ?? "(неизвестно)";
        await EnsureMarkerAsync();
        // Serialise independent test processes too. xUnit collections only protect a single
        // process; two launches must never truncate each other's synthetic fixtures.
        _suiteLease = await _dataSource.OpenConnectionAsync();
        await using (var lease = new NpgsqlCommand("SELECT pg_advisory_lock(2026112801)", _suiteLease))
        {
            lease.CommandTimeout = 600;
            await lease.ExecuteNonQueryAsync();
        }
        await using (var context = CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        await ResetAsync();
    }

    public AncientGameContext CreateContext() => new(_options);

    /// <summary>Очищает только тестовые таблицы и заново загружает тестовые данные.</summary>
    public async Task ResetAsync()
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE \"Players\", \"Cities\", \"Continents\", \"SupportTickets\", \"PromoCodes\", \"DungeonCompletions\", \"PlayerHeroes\", \"PlayerHeroLevelResources\", \"Squads\", \"SquadMembers\", \"PlayerHeroFragments\", \"Estates\", \"Rooms\", \"EstateBuildSlots\", \"CommandReceipts\" " +
            ", \"Guilds\" RESTART IDENTITY CASCADE");
        await TestSeed.SeedAsync(context);
    }

    internal async Task<string?> ScalarAsync(string sql)
    {
        await using var command = _dataSource.CreateCommand(sql);
        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? null : Convert.ToString(result, CultureInfo.InvariantCulture);
    }

    internal async Task<int> CountAsync(string sql)
    {
        var raw = await ScalarAsync(sql);
        return raw is null ? 0 : int.Parse(raw, CultureInfo.InvariantCulture);
    }

    private async Task EnsureMarkerAsync()
    {
        // The fixture must verify an external marker, never bless an arbitrary existing DB.
        var comment = await ScalarAsync("SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()");
        TestDatabaseMarker.Require(comment);

        await using (var create = _dataSource.CreateCommand("""
            CREATE TABLE IF NOT EXISTS test_environment_marker (
                id integer PRIMARY KEY,
                database_name text NOT NULL,
                purpose text NOT NULL,
                harness text NOT NULL,
                created_at timestamptz NOT NULL DEFAULT now()
            )
            """))
        {
            await create.ExecuteNonQueryAsync();
        }

        await using (var insert = _dataSource.CreateCommand("""
            INSERT INTO test_environment_marker (id, database_name, purpose, harness)
            VALUES (1, @database, 'Ancient Game integration tests only', 'S12')
            ON CONFLICT (id) DO NOTHING
            """))
        {
            insert.Parameters.AddWithValue("database", DatabaseName);
            await insert.ExecuteNonQueryAsync();
        }

        var markedDatabase = await ScalarAsync(
            "SELECT database_name FROM test_environment_marker WHERE id = 1");

        if (!string.Equals(markedDatabase, DatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Маркер тестового контура указывает базу '{markedDatabase}', а подключение идёт к " +
                $"'{DatabaseName}'. Отказ от работы: база не является тестовой.");
        }
    }

    public async Task DisposeAsync()
    {
        if (_suiteLease is not null) await _suiteLease.DisposeAsync();
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }
    }
}

[CollectionDefinition(PostgresFixture.CollectionName, DisableParallelization = true)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
}
