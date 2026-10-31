using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Models;
using AncientServer.Models.DTOs;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// S13: конкурентная добыча. Проверки идут на изолированном PostgreSQL (S12), потому что
/// защита построена на блокировках строк БД, а не на lock в памяти процесса: те же запросы
/// из разных экземпляров сервера ведут себя так же, как эти параллельные контексты.
///
/// Что доказывается: сбор не выдаёт больше, чем было в шахте; обновления одного игрока
/// не теряются; второй сбор ждёт блокировку строки города, а не читает устаревший остаток;
/// ошибка сохранения откатывает и шахту, и игрока.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class GatheringConcurrencyTests : IAsyncLifetime
{
    private const int SeedCityId = 1;
    private const string SecondPlayerId = "test-player-0002";
    private const int SecondPlayerPlatinum = 0;

    private readonly PostgresFixture _db;

    public GatheringConcurrencyTests(PostgresFixture db)
    {
        _db = db;
    }

    // Фикстура общая на всю коллекцию, поэтому состояние возвращается к тестовым
    // данным до и после каждого теста: конкурентные сборы меняют остаток шахты,
    // а другие интеграционные тесты ожидают исходный набор (S12).
    public Task InitializeAsync() => _db.ResetAsync();

    public async Task DisposeAsync()
    {
        try
        {
            await DropFailingPlayerUpdateTriggerAsync();
        }
        finally
        {
            await _db.ResetAsync();
        }
    }

    [PostgresFact]
    public async Task ParallelGathers_BySamePlayer_DoNotLosePlayerUpdates()
    {
        // 10 одновременных сборов по 1 из шахты с остатком 10: без блокировки строки
        // каждый прочитал бы остаток 10 и записал бы «платина + 1» от одного и того же
        // значения 100, то есть начисление потерялось бы.
        var results = await GatherConcurrentlyAsync(
            Enumerable.Repeat(TestSeed.PlayerId, 10).ToArray(),
            TestSeed.MineId,
            amount: 1);

        Assert.Equal(10, results.Sum(GatheredOf));

        var state = await ReadStateAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + 10, state.Platinum);
        Assert.Equal(0, state.SpiritEnergy);

        // Остаток стал нулевым ровно один раз, поэтому в городе одна новая шахта
        // с полным запасом, а старая исчезла.
        var mine = Assert.Single(state.Mines);
        Assert.NotEqual(TestSeed.MineId, mine.Id);
        Assert.Equal(10, mine.Amount);
        Assert.True(mine.Amount <= mine.MaxAmount);
    }

    [PostgresFact]
    public async Task ParallelGathers_ByTwoPlayers_DoNotDuplicateMineResource()
    {
        await AddSecondPlayerAsync();

        // Два игрока одновременно просят по 6 из шахты с остатком 10: суммарно
        // они могут получить только 10, второй получает фактический остаток (4).
        var results = await GatherConcurrentlyAsync(
            new[] { TestSeed.PlayerId, SecondPlayerId },
            TestSeed.MineId,
            amount: 6);

        Assert.Equal(new[] { 4, 6 }, results.Select(GatheredOf).OrderBy(value => value).ToArray());

        var first = await ReadStateAsync(TestSeed.PlayerId);
        var second = await ReadStateAsync(SecondPlayerId);
        var credited = first.Platinum - TestSeed.PlayerPlatinum + (second.Platinum - SecondPlayerPlatinum);

        Assert.Equal(10, credited);
        Assert.Equal(10, results.Sum(GatheredOf));
        Assert.Equal(0, first.SpiritEnergy);
        Assert.Equal(0, second.SpiritEnergy);

        var mine = Assert.Single(first.Mines);
        Assert.NotEqual(TestSeed.MineId, mine.Id);
        Assert.Equal(10, mine.Amount);
    }


    [PostgresFact]
    public async Task GatherFromAnotherProcess_WaitsForCityRowLock()
    {
        // Другой процесс уже держит строку города (эквивалент второго экземпляра сервера).
        await using var holder = _db.CreateContext();
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await GatheringLock.LockCityAsync(holder, SeedCityId);

        await using var gatherContext = _db.CreateContext();
        var controller = CreateController(gatherContext, TestSeed.PlayerId);
        var gather = controller.GatherMine(
            TestSeed.MineId,
            new GatherMineRequest { Amount = 5 });

        var early = await Task.WhenAny(gather, Task.Delay(TimeSpan.FromMilliseconds(750)));

        // Пока блокировка удерживается, сбор не должен ни завершиться, ни выдать ресурс.
        Assert.NotSame(gather, early);
        Assert.False(gather.IsCompleted);

        await holderTransaction.RollbackAsync();

        var result = await gather.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(5, GatheredOf(result));

        var state = await ReadStateAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + 5, state.Platinum);

        var mine = Assert.Single(state.Mines);
        Assert.Equal(TestSeed.MineId, mine.Id);
        Assert.Equal(5, mine.Amount);
    }

    [PostgresFact]
    public async Task Gather_WhenSaveFails_RollsBackMineAndPlayer()
    {
        await InstallFailingPlayerUpdateTriggerAsync();

        try
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, TestSeed.PlayerId);

            // Ошибка возникает при сохранении второго участника транзакции (игрока),
            // уже после того, как шахта была изменена в том же SaveChanges.
            var exception = await Record.ExceptionAsync(() => controller.GatherMine(
                TestSeed.MineId,
                new GatherMineRequest { Amount = 5 }));

            Assert.NotNull(exception);
        }
        finally
        {
            await DropFailingPlayerUpdateTriggerAsync();
        }

        var state = await ReadStateAsync(TestSeed.PlayerId);

        // Откатились обе стороны: и начисление игроку, и остаток шахты.
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);
        var mine = Assert.Single(state.Mines);
        Assert.Equal(TestSeed.MineId, mine.Id);
        Assert.Equal(10, mine.Amount);
    }

    /// <summary>Запускает сборы одновременно в отдельных DbContext (отдельные подключения).</summary>
    private async Task<IActionResult[]> GatherConcurrentlyAsync(string[] playerIds, string mineId, int amount)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = playerIds.Select(async playerId =>
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, playerId);
            await start.Task;
            return await controller.GatherMine(mineId, new GatherMineRequest { PlayerId = playerId, Amount = amount });
        }).ToArray();

        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    private static GameController CreateController(AncientServer.Data.AncientGameContext context, string playerId)
    {
        var identity = new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        return new GameController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private static int GatheredOf(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        using var body = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        return body.RootElement.GetProperty("gathered").GetInt32();
    }

    private async Task<(int Platinum, int SpiritEnergy, IReadOnlyList<Mine> Mines)> ReadStateAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var player = await context.Players.AsNoTracking().SingleAsync(p => p.Id == playerId);
        var city = await context.Cities.AsNoTracking().SingleAsync(c => c.Id == SeedCityId);
        return (player.Platinum, player.SpiritEnergy, city.Mines.ToList());
    }

    private async Task AddSecondPlayerAsync()
    {
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        await using var context = _db.CreateContext();
        context.Players.Add(new Player
        {
            Id = SecondPlayerId,
            Username = "test_player_0002",
            PasswordHash = "TEST-ONLY-NOT-A-HASH",
            ContinentId = 1,
            CityId = SeedCityId,
            CreatedAt = createdAt,
            LastLogin = createdAt,
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = SecondPlayerPlatinum,
            SpiritEnergy = 0,
            Language = "ru"
        });

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Имитация сбоя БД на стороне игрока: реальный триггер PostgreSQL, а не подмена
    /// сервиса в памяти. Нужен, чтобы проверить откат уже изменённой шахты.
    /// </summary>
    private async Task InstallFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_s13_fail_player_update() RETURNS trigger
            LANGUAGE plpgsql AS $s13$
            BEGIN
                RAISE EXCEPTION 'S13: simulated failure when saving player';
            END
            $s13$
            """);

        await context.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER test_s13_fail_player_update
            BEFORE UPDATE ON "Players"
            FOR EACH ROW
            WHEN (OLD."Id" = '{TestSeed.PlayerId}')
            EXECUTE FUNCTION test_s13_fail_player_update()
            """);
    }

    private async Task DropFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """DROP TRIGGER IF EXISTS test_s13_fail_player_update ON "Players" """);
        await context.Database.ExecuteSqlRawAsync(
            "DROP FUNCTION IF EXISTS test_s13_fail_player_update()");
    }
}
