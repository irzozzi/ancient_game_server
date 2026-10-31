using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Models.DTOs;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// S16: активация промокода под конкуренцией.
///
/// Проверки идут на изолированном PostgreSQL (S12), потому что защита построена
/// на блокировке строк промокода и игрока в транзакции (<c>SELECT ... FOR UPDATE</c>),
/// а не на lock в памяти процесса.
///
/// Что доказывается: одновременная повторная активация одним игроком даёт ровно одну
/// награду и одну запись использования; общий <c>MaxUses</c> не превышается при любом
/// числе одновременных игроков; одновременная активация двух разных кодов одним игроком
/// не теряет награду; сбой сохранения откатывает и награду, и запись использования.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class PromoActivationConcurrencyTests : IAsyncLifetime
{
    private const int SecondPlayerPlatinum = 0;

    // Синтетические значения теста (не игровой баланс): фиксированная награда нужна,
    // чтобы сумму выдачи можно было проверить точно.
    private const int RewardPlatinum = 7;
    private const int RewardSpirit = 3;
    private const int RewardExperience = 5;

    private const string SecondCode = "TEST-ONLY-PROMO-2";

    private static readonly string[] ExtraPlayerIds =
    {
        "test-player-0002",
        "test-player-0003",
        "test-player-0004",
        "test-player-0005"
    };

    private readonly PostgresFixture _db;

    public PromoActivationConcurrencyTests(PostgresFixture db)
    {
        _db = db;
    }

    // Фикстура общая на всю коллекцию, поэтому состояние возвращается к тестовым
    // данным до и после каждого теста: активация начисляет награды и меняет
    // использование промокода, а другие интеграционные тесты ожидают исходный набор (S12).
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
    public async Task SamePlayer_TwoConcurrentActivations_GrantRewardOnce()
    {
        // Без транзакции и блокировки строки промокода оба запроса увидели бы пустой
        // список использовавших, оба начислили бы награду и оба записали бы использование.
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10);

        var results = await ActivateConcurrentlyAsync(new[]
        {
            (TestSeed.PlayerId, TestSeed.PromoCodeValue),
            (TestSeed.PlayerId, TestSeed.PromoCodeValue)
        });

        Assert.Single(results, IsSuccess);

        var denied = Assert.IsType<BadRequestObjectResult>(
            Assert.Single(results, result => !IsSuccess(result)));
        Assert.Equal(400, denied.StatusCode);
        Assert.Equal(
            "Вы уже активировали этот промокод",
            JsonOf(denied).GetProperty("error").GetString());

        var state = await ReadPlayerAsync(TestSeed.PlayerId);

        // Ровно одна награда, а не две.
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(RewardSpirit, state.SpiritEnergy);
        Assert.Equal(RewardExperience, state.Experience);
        Assert.Equal(1, state.Level);

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);

        // И ровно одна запись использования.
        Assert.Equal(1, promo.CurrentUses);
        Assert.Equal(new[] { TestSeed.PlayerId }, promo.UsedByPlayerIds);
    }

    [PostgresFact]
    public async Task SamePlayer_SecondActivation_IsRejectedWithoutReward()
    {
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10);

        Assert.True(IsSuccess(await ActivateOnceAsync(TestSeed.PlayerId, TestSeed.PromoCodeValue)));

        var second = await ActivateOnceAsync(TestSeed.PlayerId, TestSeed.PromoCodeValue);
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(second).StatusCode);

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);
        Assert.Equal(RewardSpirit, state.SpiritEnergy);
        Assert.Equal(RewardExperience, state.Experience);

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);
        Assert.Equal(1, promo.CurrentUses);
        Assert.Single(promo.UsedByPlayerIds);
    }

    [PostgresFact]
    public async Task TwoPlayers_MaxUsesOne_OnlyOneReceivesReward()
    {
        // Общий лимит кода: второй одновременный игрок не должен получить награду,
        // даже если оба прочитали CurrentUses = 0 до записи первого.
        await AddPlayerAsync(ExtraPlayerIds[0]);
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 1);

        var results = await ActivateConcurrentlyAsync(new[]
        {
            (TestSeed.PlayerId, TestSeed.PromoCodeValue),
            (ExtraPlayerIds[0], TestSeed.PromoCodeValue)
        });

        Assert.Single(results, IsSuccess);

        var denied = Assert.IsType<BadRequestObjectResult>(
            Assert.Single(results, result => !IsSuccess(result)));
        Assert.Equal(400, denied.StatusCode);
        Assert.Equal(
            "Лимит использований промокода исчерпан",
            JsonOf(denied).GetProperty("error").GetString());

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);
        Assert.Equal(1, promo.CurrentUses);
        Assert.Single(promo.UsedByPlayerIds);

        var first = await ReadPlayerAsync(TestSeed.PlayerId);
        var second = await ReadPlayerAsync(ExtraPlayerIds[0]);

        // Выдана ровно одна награда на двоих.
        Assert.Equal(
            TestSeed.PlayerPlatinum + RewardPlatinum,
            first.Platinum + (second.Platinum - SecondPlayerPlatinum));
    }

    [PostgresFact]
    public async Task FivePlayers_MaxUsesTwo_OnlyTwoRewards()
    {
        // Пять одновременных активаций при MaxUses = 2: лимит не превышается,
        // и каждая выдача сопровождается записью использования.
        var players = new[] { TestSeed.PlayerId }.Concat(ExtraPlayerIds).ToArray();
        foreach (var playerId in ExtraPlayerIds)
        {
            await AddPlayerAsync(playerId);
        }

        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 2);

        var results = await ActivateConcurrentlyAsync(
            players.Select(playerId => (playerId, TestSeed.PromoCodeValue)).ToArray());

        Assert.Equal(2, results.Count(IsSuccess));
        Assert.All(
            results.Where(result => !IsSuccess(result)),
            result => Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(result).StatusCode));

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);
        Assert.Equal(2, promo.CurrentUses);
        Assert.Equal(2, promo.UsedByPlayerIds.Distinct().Count());

        var totalPlatinum = SecondPlayerPlatinum * ExtraPlayerIds.Length;
        foreach (var playerId in players)
        {
            totalPlatinum += (await ReadPlayerAsync(playerId)).Platinum;
        }

        Assert.Equal(TestSeed.PlayerPlatinum + 2 * RewardPlatinum, totalPlatinum);
    }

    [PostgresFact]
    public async Task SamePlayer_TwoDifferentCodes_BothRewardsApplied()
    {
        // Разные коды не сериализуются строкой промокода, поэтому баланс защищает
        // блокировка строки игрока: без неё второе сохранение затёрло бы первое и
        // одна из двух наград потерялась бы.
        await AddPromoAsync(SecondCode);
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10);
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10, code: SecondCode);

        var results = await ActivateConcurrentlyAsync(new[]
        {
            (TestSeed.PlayerId, TestSeed.PromoCodeValue),
            (TestSeed.PlayerId, SecondCode)
        });

        Assert.All(results, result => Assert.True(IsSuccess(result)));

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + 2 * RewardPlatinum, state.Platinum);
        Assert.Equal(2 * RewardSpirit, state.SpiritEnergy);

        // 5 + 5 опыта при пороге 100 — второй уровень не достигается.
        Assert.Equal(2 * RewardExperience, state.Experience);
        Assert.Equal(1, state.Level);
    }

    [PostgresFact]
    public async Task ActivateFromAnotherProcess_WaitsForPromoRowLock()
    {
        // Другой процесс уже держит строку промокода (эквивалент второго экземпляра сервера).
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10);

        await using var holder = _db.CreateContext();
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await GatheringLock.LockPromoCodeAsync(holder, await PromoIdAsync(TestSeed.PromoCodeValue));

        await using var activateContext = _db.CreateContext();
        var controller = CreateController(activateContext, TestSeed.PlayerId);
        var activate = controller.Activate(new ActivatePromoRequest { Code = TestSeed.PromoCodeValue });

        var early = await Task.WhenAny(activate, Task.Delay(TimeSpan.FromMilliseconds(750)));

        // Пока блокировка удерживается, активация не должна ни завершиться, ни выдать награду.
        Assert.NotSame(activate, early);
        Assert.False(activate.IsCompleted);

        await holderTransaction.RollbackAsync();

        var result = await activate.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(IsSuccess(result));

        var state = await ReadPlayerAsync(TestSeed.PlayerId);
        Assert.Equal(TestSeed.PlayerPlatinum + RewardPlatinum, state.Platinum);

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);
        Assert.Equal(1, promo.CurrentUses);
    }

    [PostgresFact]
    public async Task Activate_WhenSaveFails_RollsBackRewardAndUsage()
    {
        await SetPromoAsync(RewardPlatinum, RewardSpirit, RewardExperience, maxUses: 10);
        await InstallFailingPlayerUpdateTriggerAsync();

        try
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, TestSeed.PlayerId);

            // Ошибка возникает при сохранении награды игроку, то есть уже после того,
            // как в том же SaveChanges подготовлена запись использования промокода.
            var exception = await Record.ExceptionAsync(
                () => controller.Activate(new ActivatePromoRequest { Code = TestSeed.PromoCodeValue }));

            Assert.NotNull(exception);
        }
        finally
        {
            await DropFailingPlayerUpdateTriggerAsync();
        }

        var state = await ReadPlayerAsync(TestSeed.PlayerId);

        // Откатились обе стороны: и награда, и запись использования.
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);
        Assert.Equal(0, state.Experience);
        Assert.Equal(0, state.SpiritEnergy);

        var promo = await ReadPromoAsync(TestSeed.PromoCodeValue);
        Assert.Equal(0, promo.CurrentUses);
        Assert.Empty(promo.UsedByPlayerIds);
    }

    /// <summary>Запускает активации одновременно в отдельных DbContext (отдельные подключения).</summary>
    private async Task<IActionResult[]> ActivateConcurrentlyAsync((string PlayerId, string Code)[] requests)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = requests.Select(async request =>
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, request.PlayerId);
            await start.Task;
            return await controller.Activate(new ActivatePromoRequest { Code = request.Code });
        }).ToArray();

        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    private async Task<IActionResult> ActivateOnceAsync(string playerId, string code)
    {
        await using var context = _db.CreateContext();
        var controller = CreateController(context, playerId);
        return await controller.Activate(new ActivatePromoRequest { Code = code });
    }

    private static PromoController CreateController(AncientGameContext context, string playerId)
    {
        var identity = new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        return new PromoController(context)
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

    private sealed record PromoState(int CurrentUses, string[] UsedByPlayerIds);

    private async Task<PlayerState> ReadPlayerAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var player = await context.Players.AsNoTracking().SingleAsync(p => p.Id == playerId);
        return new PlayerState(player.Platinum, player.Experience, player.SpiritEnergy, player.Level);
    }

    private async Task<PromoState> ReadPromoAsync(string code)
    {
        await using var context = _db.CreateContext();
        var promo = await context.PromoCodes.AsNoTracking().SingleAsync(p => p.Code == code);
        return new PromoState(promo.CurrentUses, promo.UsedByPlayerIds.ToArray());
    }

    private async Task<string> PromoIdAsync(string code)
    {
        await using var context = _db.CreateContext();
        return await context.PromoCodes.AsNoTracking()
            .Where(p => p.Code == code)
            .Select(p => p.Id)
            .SingleAsync();
    }

    private async Task AddPlayerAsync(string playerId)
    {
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        await using var context = _db.CreateContext();
        context.Players.Add(new Player
        {
            Id = playerId,
            Username = "test_" + playerId.Replace("test-player-", "player_"),
            PasswordHash = "TEST-ONLY-NOT-A-HASH",
            ContinentId = 1,
            CityId = 1,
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

    private async Task AddPromoAsync(string code)
    {
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        await using var context = _db.CreateContext();
        context.PromoCodes.Add(new PromoCode
        {
            Id = "test-promo-" + code.ToLowerInvariant(),
            Code = code,
            Description = "Synthetic test data (S16), not a real promo code",
            MaxUses = 10,
            CurrentUses = 0,
            IsActive = true,
            CreatedAt = createdAt,
            UsedByPlayerIds = new List<string>()
        });

        await context.SaveChangesAsync();
    }

    /// <summary>Задать награду промокода из теста: значения синтетические, не баланс.</summary>
    private async Task SetPromoAsync(int platinum, int spirit, int experience, int maxUses, string? code = null)
    {
        await using var context = _db.CreateContext();
        var promo = await context.PromoCodes.SingleAsync(p => p.Code == (code ?? TestSeed.PromoCodeValue));

        promo.RewardPlatinum = platinum;
        promo.RewardSpiritEnergy = spirit;
        promo.RewardExperience = experience;
        promo.MaxUses = maxUses;

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Имитация сбоя БД на стороне игрока: реальный триггер PostgreSQL, а не подмена
    /// сервиса в памяти. Нужен, чтобы проверить откат уже подготовленной записи использования.
    /// </summary>
    private async Task InstallFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_s16_fail_player_update() RETURNS trigger
            LANGUAGE plpgsql AS $s16$
            BEGIN
                RAISE EXCEPTION 'S16: simulated failure when saving player';
            END
            $s16$
            """);

        await context.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER test_s16_fail_player_update
            BEFORE UPDATE ON "Players"
            FOR EACH ROW
            WHEN (OLD."Id" = '{TestSeed.PlayerId}')
            EXECUTE FUNCTION test_s16_fail_player_update()
            """);
    }

    private async Task DropFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """DROP TRIGGER IF EXISTS test_s16_fail_player_update ON "Players" """);
        await context.Database.ExecuteSqlRawAsync(
            "DROP FUNCTION IF EXISTS test_s16_fail_player_update()");
    }
}
