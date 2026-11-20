using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AncientServer.Tests;

/// <summary>
/// E02-02: миграция <c>AddEstatesAndRooms</c> на изолированном PostgreSQL (S12).
///
/// Критерий «настоящих данных игроков миграция не выдаёт» доказывается прогоном:
/// схема откатывается к состоянию до E02-02, в базу пишется «старый» игрок, затем
/// применяются все миграции. Таблицы поместий и комнат появляются пустыми, а старые
/// строки остаются с прежними значениями.
///
/// Рабочая БД не используется: контур S12 (loopback, ancient_game_test*, маркер базы).
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class EstateMigrationTests : IAsyncLifetime
{
    /// <summary>Последняя миграция до E02-02 — состояние схемы «без поместий».</summary>
    private const string PreviousMigration = "20261101072551_AddCombatSessions";

    private const string OldPlayerId = "test-old-player-0002";
    private const string OldPlayerUsername = "test_old_player_0002";
    private const int OldPlayerPlatinum = 777;
    private const int OldPlayerLevel = 12;

    private static readonly DateTime OldTimestamp = new(2025, 6, 6, 6, 6, 6, DateTimeKind.Utc);

    private const string EstateTableCount = """
        SELECT count(*) FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name IN ('Estates', 'Rooms', 'EstateBuildSlots')
        """;

    private readonly PostgresFixture _db;

    public EstateMigrationTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public async Task DisposeAsync()
    {
        await EnsureLatestSchemaAsync();
        await _db.ResetAsync();
    }

    [PostgresFact]
    public async Task Migration_AddsEstateTablesEmpty_AndKeepsOldPlayers()
    {
        // 1. «Старые» данные игрока. Вставляются до отката схемы: текущая модель знает
        // колонки, которых в схеме E02-02 ещё не было (например, DonationCoins E02-03).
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
                SpiritEnergy = 0,
                Language = "ru"
            });
            await context.SaveChangesAsync();
        }

        var playersBefore = await _db.CountAsync("SELECT count(*) FROM \"Players\"");

        // 2. Схема до E02-02: таблиц поместий, комнат и слотов ещё нет; строки игроков
        // откат схемы сохраняет.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        Assert.Equal(0, await _db.CountAsync(EstateTableCount));

        // 3. Применяем все миграции, включая AddEstatesAndRooms.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        // 4. Таблицы появились и пусты: миграция не выдаёт ни поместье, ни комнату, ни слот.
        Assert.Equal(3, await _db.CountAsync(EstateTableCount));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"Estates\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"Rooms\""));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"EstateBuildSlots\""));

        // 5. Старые данные не удалены и не переписаны.
        Assert.Equal(playersBefore, await _db.CountAsync("SELECT count(*) FROM \"Players\""));
        await using (var context = _db.CreateContext())
        {
            var oldPlayer = await context.Players.SingleAsync(p => p.Id == OldPlayerId);
            Assert.Equal(OldPlayerUsername, oldPlayer.Username);
            Assert.Equal(OldPlayerPlatinum, oldPlayer.Platinum);
            Assert.Equal(OldPlayerLevel, oldPlayer.Level);
            Assert.Equal(OldTimestamp, oldPlayer.CreatedAt);
            Assert.True(await context.Players.AnyAsync(p => p.Id == TestSeed.PlayerId));
        }
    }

    private async Task EnsureLatestSchemaAsync()
    {
        await using var context = _db.CreateContext();
        await context.GetService<IMigrator>().MigrateAsync();
    }
}
