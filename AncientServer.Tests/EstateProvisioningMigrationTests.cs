using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AncientServer.Tests;

/// <summary>
/// E02-03: миграция <c>AddEstateProvisioning</c> на изолированном PostgreSQL (S12).
///
/// Критерий «задним числом ресурсы всем игрокам не выдаются» доказывается прогоном:
/// схема откатывается к состоянию до E02-03, «старый» игрок существует, затем применяются
/// все миграции. У игрока появляется кошелёк златников со значением 0, а поместий,
/// отрядов и квитанций не появляется; прежние платина/дух не переписаны.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class EstateProvisioningMigrationTests : IAsyncLifetime
{
    /// <summary>Последняя миграция до E02-03 — состояние схемы без кошелька и квитанций.</summary>
    private const string PreviousMigration = "20261117072036_AddEstatesAndRooms";

    private const string OldPlayerId = "test-old-provision-0001";
    private const string OldPlayerUsername = "test_old_prov_0001";
    private const int OldPlayerPlatinum = 777;
    private const int OldPlayerSpirit = 11;
    private const int OldPlayerLevel = 12;

    private static readonly DateTime OldTimestamp = new(2025, 5, 5, 5, 5, 5, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public EstateProvisioningMigrationTests(PostgresFixture db) => _db = db;

    public Task InitializeAsync() => _db.ResetAsync();

    public async Task DisposeAsync()
    {
        await EnsureLatestSchemaAsync();
        await _db.ResetAsync();
    }

    [PostgresFact]
    public async Task Migration_AddsDonationWalletWithZero_AndCreatesNoGrants()
    {
        // 1. «Старый» игрок существует до миграции E02-03.
        await using (var context = _db.CreateContext())
        {
            context.Players.Add(new Player
            {
                Id = OldPlayerId,
                Username = OldPlayerUsername,
                PasswordHash = "TEST-ONLY-NOT-A-HASH",
                ContinentId = 1,
                CityId = 1,
                CreatedAt = OldTimestamp,
                LastLogin = OldTimestamp,
                IsActive = true,
                Level = OldPlayerLevel,
                Experience = 7,
                Platinum = OldPlayerPlatinum,
                SpiritEnergy = OldPlayerSpirit,
                DonationCoins = 5,
                Language = "ru"
            });
            await context.SaveChangesAsync();
        }

        // 2. Схема до E02-03: колонки и таблиц новой карточки ещё нет.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        Assert.Equal(0, await _db.CountAsync(ColumnCount("DonationCoins")));
        Assert.Equal(0, await _db.CountAsync(TableCount("CommandReceipts")));

        // 3. Применяем все миграции, включая AddEstateProvisioning.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        // 4. Колонка и таблицы появились; индексы уникальны.
        Assert.Equal(1, await _db.CountAsync(ColumnCount("DonationCoins")));
        Assert.Equal(1, await _db.CountAsync(TableCount("CommandReceipts")));
        Assert.Equal(1, await _db.CountAsync("""
            SELECT count(*) FROM pg_indexes
            WHERE tablename = 'Estates' AND indexname = 'UX_Estates_OwnerId'
              AND indexdef LIKE '%UNIQUE%'
            """));
        Assert.Equal(1, await _db.CountAsync("""
            SELECT count(*) FROM pg_indexes
            WHERE tablename = 'CommandReceipts'
              AND indexname = 'UX_CommandReceipts_Owner_Scope_Command'
              AND indexdef LIKE '%UNIQUE%'
            """));

        // 5. Старый игрок сохранён, златники не начислены задним числом.
        await using (var context = _db.CreateContext())
        {
            var player = await context.Players.SingleAsync(p => p.Id == OldPlayerId);
            Assert.Equal(OldPlayerUsername, player.Username);
            Assert.Equal(OldPlayerPlatinum, player.Platinum);
            Assert.Equal(OldPlayerSpirit, player.SpiritEnergy);
            Assert.Equal(0, player.DonationCoins);
            Assert.Equal(OldPlayerLevel, player.Level);
            Assert.Equal(OldTimestamp, player.CreatedAt);
        }

        // 6. Поместий, комнат, слотов, отрядов и квитанций миграция не создаёт.
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"Estates\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"Rooms\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"EstateBuildSlots\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"Squads\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"CommandReceipts\""));
    }

    private async Task EnsureLatestSchemaAsync()
    {
        await using var context = _db.CreateContext();
        await context.GetService<IMigrator>().MigrateAsync();
    }

    private static string ColumnCount(string column) => $"""
        SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Players' AND column_name = '{column}'
        """;

    private static string TableCount(string table) => $"""
        SELECT count(*) FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name = '{table}'
        """;
}
