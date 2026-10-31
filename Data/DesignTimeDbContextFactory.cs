using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AncientServer.Data
{
    /// <summary>
    /// D05: фабрика нужна только команде <c>dotnet ef migrations</c> (добавление колонки
    /// <c>Cities.ContentId</c>). Строка подключения — заглушка на закрытый порт: design-time
    /// не читает appsettings и не подключается ни к рабочей, ни к тестовой БД.
    /// </summary>
    public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AncientGameContext>
    {
        private const string DesignTimeOnlyConnectionString =
            "Host=127.0.0.1;Port=1;Database=design_time_only;Username=design_time_only;Password=design_time_only";

        public AncientGameContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<AncientGameContext>()
                .UseNpgsql(DesignTimeOnlyConnectionString)
                .Options;

            return new AncientGameContext(options);
        }
    }
}
