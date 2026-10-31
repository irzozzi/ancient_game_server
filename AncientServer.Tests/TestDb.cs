using AncientServer.Data;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// Контекст БД для тестов, которые не должны работать с реальными данными.
/// Строка подключения намеренно ведёт на закрытый порт: любой запрос к БД
/// завершится ошибкой, поэтому тест, который «случайно» пошёл в PostgreSQL,
/// падает, а не незаметно меняет рабочую базу.
/// </summary>
internal static class TestDb
{
    public const string UnreachableConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1;Command Timeout=1";

    public static AncientGameContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AncientGameContext>()
            .UseNpgsql(UnreachableConnectionString)
            .Options;

        return new AncientGameContext(options);
    }
}
