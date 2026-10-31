using AncientServer.Data;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// S12: интеграционные проверки изолированного PostgreSQL.
/// Без ANCIENT_TEST_DB_CONNECTION тесты помечаются Skipped (см. PostgresFactAttribute),
/// с ней — работают только с отдельным кластером на loopback.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class PostgresHarnessTests
{
    private readonly PostgresFixture _db;

    public PostgresHarnessTests(PostgresFixture db)
    {
        _db = db;
    }

    [PostgresFact]
    public async Task Database_IsExplicitlyIdentifiedAsTestEnvironment()
    {
        Assert.StartsWith(TestPostgres.DatabasePrefix, _db.DatabaseName, StringComparison.Ordinal);
        Assert.DoesNotContain("prod", _db.DatabaseName, StringComparison.OrdinalIgnoreCase);

        var reportedDatabase = await _db.ScalarAsync("SELECT current_database()");
        Assert.Equal(_db.DatabaseName, reportedDatabase);

        var applicationName = await _db.ScalarAsync("SELECT current_setting('application_name')");
        Assert.Equal(TestPostgres.ApplicationName, applicationName);

        var marker = await _db.ScalarAsync(
            "SELECT database_name FROM test_environment_marker WHERE id = 1");
        Assert.Equal(_db.DatabaseName, marker);

        var comment = await _db.ScalarAsync(
            "SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()");
        Assert.NotNull(comment);
        Assert.Contains("integration test", comment, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task Migrations_AreApplied_AndTestDataIsPresent()
    {
        await using var context = _db.CreateContext();

        Assert.Empty(await context.Database.GetPendingMigrationsAsync());

        var tableCount = await _db.CountAsync("""
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema = 'public'
              AND table_name IN ('Continents', 'Cities', 'Players', 'SupportTickets', 'PromoCodes')
            """);
        Assert.Equal(5, tableCount);

        var continent = await context.Continents.SingleAsync(c => c.Id == 1);
        Assert.Equal(TestSeed.ContinentName, continent.Name);

        var city = await context.Cities.SingleAsync(c => c.Id == 1);
        Assert.Equal(TestSeed.CityName, city.Name);
        Assert.Single(city.Mines);
        Assert.Equal(TestSeed.MineId, city.Mines[0].Id);
        Assert.Single(city.MobCamps);
        Assert.Single(city.Dungeons);

        var player = await context.Players.SingleAsync(p => p.Id == TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerUsername, player.Username);
        Assert.Equal(TestSeed.PlayerPlatinum, player.Platinum);

        var promo = await context.PromoCodes.SingleAsync(p => p.Code == TestSeed.PromoCodeValue);
        Assert.True(promo.IsActive);
    }

    [PostgresFact]
    public async Task Reset_RestoresSeedData_AndKeepsMarker()
    {
        await using (var context = _db.CreateContext())
        {
            var player = await context.Players.SingleAsync(p => p.Id == TestSeed.PlayerId);
            player.Platinum = 999_999;
            await context.SaveChangesAsync();
        }

        await _db.ResetAsync();

        await using (var context = _db.CreateContext())
        {
            var player = await context.Players.SingleAsync(p => p.Id == TestSeed.PlayerId);
            Assert.Equal(TestSeed.PlayerPlatinum, player.Platinum);
            Assert.Equal(1, await context.Players.CountAsync());
        }

        var marker = await _db.ScalarAsync(
            "SELECT database_name FROM test_environment_marker WHERE id = 1");
        Assert.Equal(_db.DatabaseName, marker);
    }
}
