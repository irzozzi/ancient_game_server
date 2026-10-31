using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// S12: проверки защиты тестового контура без подключения к БД.
/// </summary>
public class TestPostgresGuardTests
{
    private const string Valid =
        "Host=127.0.0.1;Port=55432;Database=ancient_game_test;Username=ancient_test";

    [Fact]
    public void Guard_AcceptsTestDatabase_AndForcesSafeSettings()
    {
        var guarded = TestPostgres.Guard(
            "Host=localhost;Port=55432;Database=ancient_game_test_scenario1;Username=ancient_test;" +
            "Application Name=some-production-app;Timeout=60;Pooling=true");

        var builder = new NpgsqlConnectionStringBuilder(guarded);

        Assert.Equal("ancient_game_test_scenario1", builder.Database);
        Assert.Equal(TestPostgres.ApplicationName, builder.ApplicationName);
        Assert.False(builder.Pooling);
        Assert.Equal(5, builder.Timeout);
        Assert.Equal(30, builder.CommandTimeout);
    }

    [Fact]
    public void Guard_AcceptsIpv6Loopback()
    {
        var guarded = TestPostgres.Guard(
            "Host=::1;Port=55432;Database=ancient_game_test;Username=ancient_test");

        Assert.Equal("::1", new NpgsqlConnectionStringBuilder(guarded).Host);
    }

    [Theory]
    [InlineData("ancient_game")]
    [InlineData("ancient_game_dev")]
    [InlineData("postgres")]
    [InlineData("template1")]
    public void Guard_RejectsNonTestDatabaseNames(string database)
    {
        var connectionString =
            $"Host=127.0.0.1;Port=55432;Database={database};Username=ancient_test";

        var error = Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard(connectionString));

        Assert.Contains(TestPostgres.DatabasePrefix, error.Message);
    }

    [Theory]
    [InlineData("ancient_game_test_prod")]
    [InlineData("ancient_game_test_production")]
    [InlineData("ancient_game_test_live")]
    public void Guard_RejectsProductionMarkers_InDatabaseName(string database)
    {
        var connectionString =
            $"Host=127.0.0.1;Port=55432;Database={database};Username=ancient_test";

        var error = Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard(connectionString));

        Assert.Contains("не может использоваться для тестов", error.Message);
    }

    [Theory]
    [InlineData("db.example.com")]
    [InlineData("10.0.0.5")]
    [InlineData("localhost.example.com")]
    [InlineData("192.168.1.10")]
    public void Guard_RejectsNonLoopbackHosts(string host)
    {
        var connectionString =
            $"Host={host};Port=55432;Database=ancient_game_test;Username=ancient_test";

        var error = Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard(connectionString));

        Assert.Contains("loopback", error.Message);
    }

    [Fact]
    public void Guard_RejectsEmptyConnectionString()
    {
        Assert.Throws<InvalidOperationException>(() => TestPostgres.Guard("   "));
    }

    [Fact]
    public void Guard_RejectsGarbage()
    {
        Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard("this-is-not-a-connection-string"));
    }

    [Fact]
    public void Guard_RejectsMissingUsername()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard("Host=127.0.0.1;Port=55432;Database=ancient_game_test"));

        Assert.Contains("Username", error.Message);
    }

    [Fact]
    public void Guard_RejectsMissingDatabase()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => TestPostgres.Guard("Host=127.0.0.1;Port=55432;Username=ancient_test"));

        Assert.Contains("Database", error.Message);
    }
}
