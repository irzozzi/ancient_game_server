using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AncientServer.Tests;

/// <summary>
/// H02: миграция <c>AddPlayerHeroes</c> на изолированном PostgreSQL (S12).
///
/// Критерий «данные старых игроков не удаляются» доказывается не чтением файла миграции,
/// а прогоном: схема откатывается к состоянию до H02, в базу пишется «старый» игрок
/// с данными, затем применяются все миграции. После этого таблица героев существует,
/// а старые строки на месте с прежними значениями.
///
/// Рабочая БД не используется: контур S12 (loopback, ancient_game_test*, маркер базы).
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class PlayerHeroMigrationTests : IAsyncLifetime
{
    /// <summary>Последняя миграция до H02 — состояние схемы «без героев».</summary>
    private const string PreviousMigration = "20261030045824_AddCityContentId";

    private const string OldPlayerId = "test-old-player-0001";
    private const string OldPlayerUsername = "test_old_player_0001";
    private const int OldPlayerPlatinum = 4242;
    private const int OldPlayerLevel = 17;
    private const string OldDungeonId = "test-dungeon-0001";

    private static readonly DateTime OldTimestamp = new(2025, 5, 5, 5, 5, 5, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public PlayerHeroMigrationTests(PostgresFixture db)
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
    public async Task Migration_AddsHeroTable_WithoutRemovingOldPlayerData()
    {
        // 1. «Старые» данные игрока. Вставляются до отката схемы: текущая модель знает
        // колонки, которых в старой схеме ещё не было (например, DonationCoins E02-03).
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
                Experience = 123,
                Platinum = OldPlayerPlatinum,
                SpiritEnergy = 0,
                Language = "ru"
            });

            context.DungeonCompletions.Add(new DungeonCompletion
            {
                PlayerId = TestSeed.PlayerId,
                DungeonId = OldDungeonId,
                CompletedOn = new DateOnly(2026, 3, 3),
                CompletedAtUtc = OldTimestamp
            });

            await context.SaveChangesAsync();
        }

        var playersBefore = await _db.CountAsync("SELECT count(*) FROM \"Players\"");
        var completionsBefore = await _db.CountAsync("SELECT count(*) FROM \"DungeonCompletions\"");
        var promoCodesBefore = await _db.CountAsync("SELECT count(*) FROM \"PromoCodes\"");

        // 2. Схема до H02: таблицы PlayerHeroes ещё нет; строки игроков откат сохраняет.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        Assert.Equal(0, await _db.CountAsync("""
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name = 'PlayerHeroes'
            """));

        // 3. Применяем все миграции, включая AddPlayerHeroes.
        await using (var context = _db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        // 4. Таблица героев появилась и пуста: миграция ничего не выдумывает.
        Assert.Equal(1, await _db.CountAsync("""
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name = 'PlayerHeroes'
            """));
        Assert.Equal(0, await _db.CountAsync("SELECT count(*) FROM \"PlayerHeroes\""));

        // 5. Старые данные не удалены и не переписаны.
        Assert.Equal(playersBefore, await _db.CountAsync("SELECT count(*) FROM \"Players\""));
        Assert.Equal(completionsBefore, await _db.CountAsync("SELECT count(*) FROM \"DungeonCompletions\""));
        Assert.Equal(promoCodesBefore, await _db.CountAsync("SELECT count(*) FROM \"PromoCodes\""));

        await using (var context = _db.CreateContext())
        {
            var oldPlayer = await context.Players.SingleAsync(p => p.Id == OldPlayerId);
            Assert.Equal(OldPlayerUsername, oldPlayer.Username);
            Assert.Equal(OldPlayerPlatinum, oldPlayer.Platinum);
            Assert.Equal(OldPlayerLevel, oldPlayer.Level);
            Assert.Equal(OldTimestamp, oldPlayer.CreatedAt);

            // Игрок из тестового набора S12 тоже на месте.
            Assert.True(await context.Players.AnyAsync(p => p.Id == TestSeed.PlayerId));
        }
    }

    [PostgresFact]
    public async Task RosterMigration_RefusesDuplicates_WithoutDeletingThem()
    {
        await using var db = _db.CreateContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261031035726_AddPlayerHeroLevelResources");
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "PlayerHeroes" ("Id", "PlayerId", "TemplateId", "TemplateVersion", "Level", "Stars", "CreatedAtUtc")
                VALUES ('dup-a', 'test-player-0001', 'heroes.hero.duplicate', 1, 1, 1, now()),
                       ('dup-b', 'test-player-0001', 'heroes.hero.duplicate', 2, 2, 1, now());
                """);
            var error = await Record.ExceptionAsync(() => migrator.MigrateAsync());
            Assert.NotNull(error);
            Assert.Contains("Duplicate owned hero templates found", error.Message);
            Assert.Equal(2, await _db.CountAsync("""SELECT count(*) FROM "PlayerHeroes" WHERE "Id" IN ('dup-a', 'dup-b')"""));
        }
        finally
        {
            // Only these synthetic test rows; production conflicts require a human decision.
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "PlayerHeroes" WHERE "Id" IN ('dup-a', 'dup-b')""");
            await migrator.MigrateAsync();
        }
    }

    private async Task EnsureLatestSchemaAsync()
    {
        await using var context = _db.CreateContext();
        await context.GetService<IMigrator>().MigrateAsync();
    }
}
