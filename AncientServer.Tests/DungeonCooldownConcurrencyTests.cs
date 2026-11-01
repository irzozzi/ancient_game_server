using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// S15: суточный допуск в подземелье. Правило взято из источника
/// (/Users/yarul/Downloads/логика мира.docx, §3.4): «любой игрок может побывать
/// в каждом подземелье раз в сутки, обновляются с началом нового дня».
///
/// Проверки идут на изолированном PostgreSQL (S12), потому что защита построена
/// на блокировке строки игрока и на ключе таблицы DungeonCompletions, а не на lock
/// в памяти процесса.
///
/// Что доказывается: два одновременных входа одного игрока дают ровно одну награду;
/// два разных игрока проходят одно подземелье независимо; повторный вход в те же
/// сутки отклоняется без награды; отметка за прошлые сутки не блокирует новые;
/// сбой сохранения откатывает и награду, и отметку.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class DungeonCooldownConcurrencyTests : IAsyncLifetime
{
    private const int SeedCityId = 1;
    private const string SecondPlayerId = "test-player-0002";
    private const int SecondPlayerPlatinum = 0;

    // Синтетические значения теста (не игровой баланс): фиксированная награда нужна,
    // чтобы сумму выдачи можно было проверить точно. min == max отключает случайность.
    private const int RewardExperience = 5;
    private const int RewardPlatinum = 7;
    private const int RewardSpirit = 3;

    private readonly PostgresFixture _db;

    public DungeonCooldownConcurrencyTests(PostgresFixture db)
    {
        _db = db;
    }

    // Фикстура общая на всю коллекцию, поэтому состояние возвращается к тестовым
    // данным до и после каждого теста: вход в подземелье начисляет награды
    // и оставляет отметки, а другие интеграционные тесты ожидают исходный набор (S12).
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
    public async Task SamePlayer_TwoConcurrentEntries_GrantRewardOnce()
    {
        // Без транзакции и блокировки строки игрока оба запроса увидели бы пустую
        // таблицу отметок, оба начислили бы награду и оба записали бы прохождение.
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);

        var results = await EnterConcurrentlyAsync(
            new[] { TestSeed.PlayerId, TestSeed.PlayerId },
            TestSeed.DungeonId);

        Assert.Single(results, IsSuccess);

        var denied = Assert.IsType<BadRequestObjectResult>(
            Assert.Single(results, result => !IsSuccess(result)));
        Assert.Equal(400, denied.StatusCode);

        var body = JsonOf(denied);
        Assert.Equal(
            "Подземелье уже пройдено. Ожидайте обновления.",
            body.GetProperty("error").GetString());

        var state = await ReadPlayerAsync(TestSeed.PlayerId);

        // Ровно одна награда, а не две.
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(RewardExperience, state.Experience);
        Assert.Equal(RewardSpirit, state.SpiritEnergy);
        Assert.Equal(1, state.Level);

        // И ровно одна отметка о прохождении за текущие сутки.
        Assert.Equal(1, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
    }

    [PostgresFact]
    public async Task TwoPlayers_EnterSameDungeon_BothGetReward()
    {
        // Ключевая проверка охвата: ограничение персональное, а не на объект города.
        // При прежнем общем поле Dungeon.LastCompletedTime второй игрок получал 400.
        await AddSecondPlayerAsync();
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);

        var results = await EnterConcurrentlyAsync(
            new[] { TestSeed.PlayerId, SecondPlayerId },
            TestSeed.DungeonId);

        Assert.All(results, result => Assert.True(IsSuccess(result)));

        var first = await ReadPlayerAsync(TestSeed.PlayerId);
        var second = await ReadPlayerAsync(SecondPlayerId);

        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, first.Platinum);
        Assert.Equal(RewardExperience, first.Experience);
        Assert.Equal(RewardSpirit, first.SpiritEnergy);

        Assert.Equal(SecondPlayerPlatinum + RewardPlatinum, second.Platinum);
        Assert.Equal(RewardExperience, second.Experience);
        Assert.Equal(RewardSpirit, second.SpiritEnergy);

        Assert.Equal(1, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
        Assert.Equal(1, await CountCompletionsAsync(SecondPlayerId, TestSeed.DungeonId));
    }

    [PostgresFact]
    public async Task SamePlayer_SecondEntrySameDay_IsRejectedWithoutReward()
    {
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);

        Assert.True(IsSuccess(await EnterOnceAsync(TestSeed.PlayerId)));

        var second = await EnterOnceAsync(TestSeed.PlayerId);
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(second).StatusCode);

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(RewardExperience, state.Experience);
        Assert.Equal(RewardSpirit, state.SpiritEnergy);
        Assert.Equal(1, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
    }

    [PostgresFact]
    public async Task CompletionOfOnePlayer_DoesNotHideDungeonFromAnother()
    {
        // Читающая часть того же правила: GetMyDungeons считает доступность по игроку.
        await AddSecondPlayerAsync();

        Assert.True(IsSuccess(await EnterOnceAsync(TestSeed.PlayerId)));

        var firstView = await ReadDungeonViewAsync(TestSeed.PlayerId);
        Assert.False(firstView.IsAvailable);
        Assert.False(firstView.CanEnter);
        Assert.True(firstView.HoursLeft > 0);

        var secondView = await ReadDungeonViewAsync(SecondPlayerId);
        Assert.True(secondView.IsAvailable);
        Assert.True(secondView.CanEnter);
        Assert.Equal(0, secondView.HoursLeft);

        // И второй игрок действительно может пройти подземелье в те же сутки.
        Assert.True(IsSuccess(await EnterOnceAsync(SecondPlayerId)));
    }

    [PostgresFact]
    public async Task CompletionFromPreviousDay_DoesNotBlockNewDay()
    {
        // «Обновляются с началом нового дня»: отметка прошлых суток допуск не закрывает,
        // даже если с момента прохождения прошло меньше 24 часов (вчера 23:50 → сегодня 00:10).
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);

        var today = DungeonCooldown.CurrentDayUtc(DateTime.UtcNow);
        await AddCompletionAsync(TestSeed.PlayerId, TestSeed.DungeonId, today.AddDays(-1));

        var result = await EnterOnceAsync(TestSeed.PlayerId);
        Assert.True(IsSuccess(result));

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(RewardExperience, state.Experience);

        Assert.Equal(2, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
    }

    [PostgresFact]
    public async Task EnterFromAnotherProcess_WaitsForPlayerRowLock()
    {
        // Другой процесс уже держит строку игрока (эквивалент второго экземпляра сервера).
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);

        await using var holder = _db.CreateContext();
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await GatheringLock.LockPlayerAsync(holder, TestSeed.PlayerId);

        await using var enterContext = _db.CreateContext();
        var controller = CreateController(enterContext, TestSeed.PlayerId);
        var enter = controller.EnterDungeonAtomicAsync(TestSeed.PlayerId, TestSeed.DungeonId);

        var early = await Task.WhenAny(enter, Task.Delay(TimeSpan.FromMilliseconds(750)));

        // Пока блокировка удерживается, вход не должен ни завершиться, ни выдать награду.
        Assert.NotSame(enter, early);
        Assert.False(enter.IsCompleted);

        await holderTransaction.RollbackAsync();

        var result = await enter.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(IsSuccess(result));

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(1, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
    }

    [PostgresFact]
    public async Task Enter_WhenSaveFails_RollsBackRewardAndCompletion()
    {
        await SetDungeonRewardsAsync(RewardExperience, RewardPlatinum, RewardSpirit);
        await InstallFailingPlayerUpdateTriggerAsync();

        try
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, TestSeed.PlayerId);

            // Ошибка возникает при сохранении награды игроку, то есть уже после того,
            // как в том же SaveChanges подготовлена отметка о прохождении.
            var exception = await Record.ExceptionAsync(() => controller.EnterDungeonAtomicAsync(TestSeed.PlayerId, TestSeed.DungeonId));

            Assert.NotNull(exception);
        }
        finally
        {
            await DropFailingPlayerUpdateTriggerAsync();
        }

        var state = await ReadPlayerAsync(TestSeed.PlayerId);

        // Откатились обе стороны: и награда, и отметка о прохождении.
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);
        Assert.Equal(0, state.Experience);
        Assert.Equal(0, state.SpiritEnergy);
        Assert.Equal(0, await CountCompletionsAsync(TestSeed.PlayerId, TestSeed.DungeonId));
    }


    /// <summary>Запускает вход одновременно в отдельных DbContext (отдельные подключения).</summary>
    private async Task<IActionResult[]> EnterConcurrentlyAsync(string[] playerIds, string dungeonId)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = playerIds.Select(async playerId =>
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, playerId);
            await start.Task;
            return await controller.EnterDungeonAtomicAsync(playerId, dungeonId);
        }).ToArray();

        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    private async Task<IActionResult> EnterOnceAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var controller = CreateController(context, playerId);
        return await controller.EnterDungeonAtomicAsync(playerId, TestSeed.DungeonId);
    }

    private async Task<DungeonView> ReadDungeonViewAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var controller = CreateController(context, playerId);

        var result = Assert.IsType<OkObjectResult>(await controller.GetMyDungeons());
        var body = JsonOf(result);

        var dungeon = body.GetProperty("dungeons")
            .EnumerateArray()
            .Single(d => d.GetProperty("Id").GetString() == TestSeed.DungeonId);

        return new DungeonView(
            dungeon.GetProperty("IsAvailable").GetBoolean(),
            dungeon.GetProperty("CanEnter").GetBoolean(),
            dungeon.GetProperty("HoursLeft").GetInt32());
    }

    private static DungeonController CreateController(AncientGameContext context, string playerId)
    {
        var identity = new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        return new DungeonController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private static bool IsSuccess(IActionResult result) => result is OkObjectResult;

    /// <summary>Тело ответа контроллера: любой ObjectResult, включая BadRequestObjectResult.</summary>
    private static JsonElement JsonOf(ObjectResult result) =>
        JsonDocument.Parse(JsonSerializer.Serialize(result.Value)).RootElement.Clone();

    private sealed record PlayerState(int Platinum, int Experience, int SpiritEnergy, int Level);

    private sealed record DungeonView(bool IsAvailable, bool CanEnter, int HoursLeft);

    private async Task<PlayerState> ReadPlayerAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var player = await context.Players.AsNoTracking().SingleAsync(p => p.Id == playerId);
        return new PlayerState(player.Platinum, player.Experience, player.SpiritEnergy, player.Level);
    }

    private async Task<int> CountCompletionsAsync(string playerId, string dungeonId)
    {
        await using var context = _db.CreateContext();
        return await context.DungeonCompletions
            .CountAsync(c => c.PlayerId == playerId && c.DungeonId == dungeonId);
    }

    private async Task AddCompletionAsync(string playerId, string dungeonId, DateOnly day)
    {
        await using var context = _db.CreateContext();
        context.DungeonCompletions.Add(new DungeonCompletion
        {
            PlayerId = playerId,
            DungeonId = dungeonId,
            CompletedOn = day,
            CompletedAtUtc = DateTime.UtcNow.AddDays(-1)
        });

        await context.SaveChangesAsync();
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

    /// <summary>Задать награду подземелья из теста: значения синтетические, не баланс.</summary>
    private async Task SetDungeonRewardsAsync(int experience, int platinum, int spirit)
    {
        await using var context = _db.CreateContext();
        var city = await context.Cities.SingleAsync(c => c.Id == SeedCityId);
        var dungeon = city.Dungeons.Single(d => d.Id == TestSeed.DungeonId);

        dungeon.RewardExp = experience;
        dungeon.RewardMinPlatinum = platinum;
        dungeon.RewardMaxPlatinum = platinum;
        dungeon.RewardMinSpirit = spirit;
        dungeon.RewardMaxSpirit = spirit;

        context.Entry(city).Property(c => c.Dungeons).IsModified = true;
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Имитация сбоя БД на стороне игрока: реальный триггер PostgreSQL, а не подмена
    /// сервиса в памяти. Нужен, чтобы проверить откат уже подготовленной отметки.
    /// </summary>
    private async Task InstallFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_s15_fail_player_update() RETURNS trigger
            LANGUAGE plpgsql AS $s15$
            BEGIN
                RAISE EXCEPTION 'S15: simulated failure when saving player';
            END
            $s15$
            """);

        await context.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER test_s15_fail_player_update
            BEFORE UPDATE ON "Players"
            FOR EACH ROW
            WHEN (OLD."Id" = '{TestSeed.PlayerId}')
            EXECUTE FUNCTION test_s15_fail_player_update()
            """);
    }

    private async Task DropFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """DROP TRIGGER IF EXISTS test_s15_fail_player_update ON "Players" """);
        await context.Database.ExecuteSqlRawAsync(
            "DROP FUNCTION IF EXISTS test_s15_fail_player_update()");
    }
}
