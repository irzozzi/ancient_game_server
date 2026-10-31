using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// S12: единственная точка получения подключения к тестовой PostgreSQL.
/// Строка подключения берётся только из переменной окружения
/// <see cref="ConnectionStringVariable"/> — appsettings, development- и
/// production-настройки намеренно не читаются.
/// </summary>
internal static class TestPostgres
{
    public const string ConnectionStringVariable = "ANCIENT_TEST_DB_CONNECTION";
    public const string DatabasePrefix = "ancient_game_test";
    public const string ApplicationName = "ancient-game-integration-tests";

    private static readonly string[] ForbiddenDatabaseNameFragments = { "prod", "production", "live" };

    /// <summary>Настроен ли тестовый контур (без обращения к серверу).</summary>
    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable));

    /// <summary>
    /// Возвращает проверенную строку подключения тестовой БД.
    /// Без переменной окружения падает с инструкцией, а не подставляет рабочую БД.
    /// </summary>
    public static string ResolveConnectionString()
    {
        var raw = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"Не задана переменная {ConnectionStringVariable}. Запустите scripts/test-db.sh up " +
                "и выполняйте тесты через scripts/test-db.sh test. Рабочая строка подключения " +
                "из appsettings/config намеренно не используется.");
        }

        return Guard(raw);
    }

    /// <summary>
    /// Защита от случайного подключения к development/production:
    /// только loopback, только база с префиксом ancient_game_test,
    /// без признаков prod/production/live в имени, с фиксированным Application Name.
    /// </summary>
    public static string Guard(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Строка подключения тестовой БД пуста.");
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new InvalidOperationException(
                "Строка подключения тестовой БД не разбирается как Npgsql connection string.", ex);
        }

        var host = builder.Host?.Trim();
        if (!IsLoopbackHost(host))
        {
            throw new InvalidOperationException(
                $"Тестовая БД должна быть на loopback-хосте (127.0.0.1/localhost/::1), получено '{host}'. " +
                "Подключение к внешнему или рабочему серверу запрещено.");
        }

        var database = builder.Database?.Trim();
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException("В строке подключения тестовой БД не указана Database.");
        }

        if (!database.StartsWith(DatabasePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Имя тестовой БД должно начинаться с '{DatabasePrefix}', получено '{database}'. " +
                "Это защита от подключения к development/production.");
        }

        foreach (var fragment in ForbiddenDatabaseNameFragments)
        {
            if (database.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Имя тестовой БД '{database}' содержит '{fragment}' и не может использоваться для тестов.");
            }
        }

        if (string.IsNullOrWhiteSpace(builder.Username))
        {
            throw new InvalidOperationException("В строке подключения тестовой БД не указан Username.");
        }

        // Фиксируем идентификацию контура на стороне сервера и предсказуемое поведение.
        builder.ApplicationName = ApplicationName;
        builder.Pooling = false;
        builder.Timeout = 5;
        builder.CommandTimeout = 30;
        builder.IncludeErrorDetail = false;

        return builder.ConnectionString;
    }

    public static bool IsLoopbackHost(string? host) =>
        host is "localhost" or "127.0.0.1" or "::1" or "[::1]";
}

/// <summary>
/// Факт интеграционного теста: без настроенной тестовой БД тест честно
/// помечается Skipped с инструкцией, а не проходит молча.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (!TestPostgres.IsConfigured)
        {
            Skip = $"Тестовая БД не настроена: задайте {TestPostgres.ConnectionStringVariable} " +
                   "(scripts/test-db.sh up или scripts/test-db.sh test).";
        }
    }
}
