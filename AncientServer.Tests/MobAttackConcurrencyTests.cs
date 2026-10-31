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
/// S14: конкурентные удары по мобу. Проверки идут на изолированном PostgreSQL (S12), потому что
/// защита построена на блокировках строк БД, а не на lock в памяти процесса: те же запросы
/// из разных экземпляров сервера ведут себя так же, как эти параллельные контексты.
///
/// Что доказывается: два одновременных завершающих удара дают ровно одну награду и один переход
/// живого моба в поверженного; урон, сохранённый одним ударом, не теряется другим; сбой сохранения
/// откатывает и смерть моба, и начисление игроку.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class MobAttackConcurrencyTests : IAsyncLifetime
{
    private const int SeedCityId = 1;
    private const string SecondPlayerId = "test-player-0002";
    private const int SecondPlayerPlatinum = 0;

    // Синтетические значения теста (не игровой баланс): фиксированная награда нужна,
    // чтобы суммарную выдачу можно было проверить точно.
    private const int RewardExperience = 5;
    private const int RewardPlatinum = 7;

    private readonly PostgresFixture _db;

    public MobAttackConcurrencyTests(PostgresFixture db)
    {
        _db = db;
    }

    // Фикстура общая на всю коллекцию, поэтому состояние возвращается к тестовым
    // данным до и после каждого теста: удары меняют здоровье моба и награды игрока,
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
    public async Task ParallelFinishingStrikes_BySamePlayer_GrantRewardOnce()
    {
        // Моб тестового набора умирает от одного удара (Health = 1). Без блокировки строки
        // города оба запроса прочитали бы живого моба и оба начислили награду.
        var results = await AttackConcurrentlyAsync(
            Enumerable.Repeat(TestSeed.PlayerId, 2).ToArray(),
            TestSeed.MobId);

        Assert.Single(results, IsKilled);

        var denied = Assert.IsType<BadRequestObjectResult>(
            Assert.Single(results, result => !IsKilled(result)));
        Assert.Equal(400, denied.StatusCode);

        using var deniedBody = JsonDocument.Parse(JsonSerializer.Serialize(denied.Value));
        Assert.Equal(
            "Моб уже повержен. Ожидайте респавна.",
            deniedBody.RootElement.GetProperty("error").GetString());

        var state = await ReadStateAsync(TestSeed.PlayerId);

        // Ровно одна награда: тестовый моб даёт 1 опыт и 0 платины.
        Assert.Equal(1, state.Experience);
        Assert.Equal(1, state.Level);
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);

        // Переход живого в поверженного сохранён один раз.
        var mob = Assert.Single(state.Mobs);
        Assert.False(mob.IsAlive);
        Assert.Equal(0, mob.Health);
        Assert.NotNull(mob.RespawnTime);
    }

    [PostgresFact]
    public async Task ParallelFinishingStrikes_ByTwoPlayers_GrantOnlyOneReward()
    {
        await AddSecondPlayerAsync();
        await SetMobRewardsAsync(RewardExperience, RewardPlatinum);

        // Два игрока бьют одного и того же моба одновременно: награду должен получить
        // только тот, чей удар действительно завершил бой.
        var results = await AttackConcurrentlyAsync(
            new[] { TestSeed.PlayerId, SecondPlayerId },
            TestSeed.MobId);

        Assert.Single(results, IsKilled);

        var first = await ReadStateAsync(TestSeed.PlayerId);
        var second = await ReadStateAsync(SecondPlayerId);

        // Суммарная выдача равна одной награде, а не двум.
        Assert.Equal(
            TestSeed.PlayerPlatinum + SecondPlayerPlatinum + RewardPlatinum,
            first.Platinum + second.Platinum);
        Assert.Equal(RewardExperience, first.Experience + second.Experience);

        var mob = Assert.Single(first.Mobs);
        Assert.False(mob.IsAlive);
        Assert.Equal(0, mob.Health);
        Assert.NotNull(mob.RespawnTime);
    }

    [PostgresFact]
    public async Task ParallelNonFinishingStrikes_KeepEveryDamage()
    {
        // Здоровье 25 и два удара по 10: без блокировки оба запроса прочитали бы 25
        // и записали бы 15, то есть один удар потерялся бы.
        await SetMobHealthAsync(25);

        var results = await AttackConcurrentlyAsync(
            Enumerable.Repeat(TestSeed.PlayerId, 2).ToArray(),
            TestSeed.MobId);

        Assert.All(results, result => Assert.False(IsKilled(result)));

        var state = await ReadStateAsync(TestSeed.PlayerId);
        var mob = Assert.Single(state.Mobs);
        Assert.True(mob.IsAlive);
        Assert.Equal(5, mob.Health);
        Assert.Equal(0, state.Experience);
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);
    }

    [PostgresFact]
    public async Task AttackFromAnotherProcess_WaitsForCityRowLock()
    {
        // Другой процесс уже держит строку города (эквивалент второго экземпляра сервера).
        await using var holder = _db.CreateContext();
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await GatheringLock.LockCityAsync(holder, SeedCityId);

        await using var attackContext = _db.CreateContext();
        var controller = CreateController(attackContext, TestSeed.PlayerId);
        var attack = controller.AttackMob(TestSeed.MobId, new AttackMobRequest());

        var early = await Task.WhenAny(attack, Task.Delay(TimeSpan.FromMilliseconds(750)));

        // Пока блокировка удерживается, удар не должен ни завершиться, ни выдать награду.
        Assert.NotSame(attack, early);
        Assert.False(attack.IsCompleted);

        await holderTransaction.RollbackAsync();

        var result = await attack.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(IsKilled(result));

        var state = await ReadStateAsync(TestSeed.PlayerId);
        Assert.Equal(1, state.Experience);
        var mob = Assert.Single(state.Mobs);
        Assert.False(mob.IsAlive);
    }

    [PostgresFact]
    public async Task Attack_WhenSaveFails_RollsBackMobDeathAndReward()
    {
        await SetMobRewardsAsync(RewardExperience, RewardPlatinum);
        await InstallFailingPlayerUpdateTriggerAsync();

        try
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, TestSeed.PlayerId);

            // Ошибка возникает при сохранении второго участника транзакции (игрока),
            // уже после того, как смерть моба была изменена в том же SaveChanges.
            var exception = await Record.ExceptionAsync(() =>
                controller.AttackMob(TestSeed.MobId, new AttackMobRequest()));

            Assert.NotNull(exception);
        }
        finally
        {
            await DropFailingPlayerUpdateTriggerAsync();
        }

        var state = await ReadStateAsync(TestSeed.PlayerId);

        // Откатились обе стороны: и награда игроку, и переход моба в поверженного.
        Assert.Equal(TestSeed.PlayerPlatinum, state.Platinum);
        Assert.Equal(0, state.Experience);

        var mob = Assert.Single(state.Mobs);
        Assert.True(mob.IsAlive);
        Assert.Equal(1, mob.Health);
        Assert.Null(mob.RespawnTime);
    }

    /// <summary>Запускает удары одновременно в отдельных DbContext (отдельные подключения).</summary>
    private async Task<IActionResult[]> AttackConcurrentlyAsync(string[] playerIds, string mobId)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = playerIds.Select(async playerId =>
        {
            await using var context = _db.CreateContext();
            var controller = CreateController(context, playerId);
            await start.Task;
            return await controller.AttackMob(mobId, new AttackMobRequest { PlayerId = playerId });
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

    private static bool IsKilled(IActionResult result)
    {
        if (result is not OkObjectResult ok)
            return false;

        using var body = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        return body.RootElement.GetProperty("isKilled").GetBoolean();
    }

    private sealed record PlayerState(int Platinum, int Experience, int Level, IReadOnlyList<MobCamp> Mobs);

    private async Task<PlayerState> ReadStateAsync(string playerId)
    {
        await using var context = _db.CreateContext();
        var player = await context.Players.AsNoTracking().SingleAsync(p => p.Id == playerId);
        var city = await context.Cities.AsNoTracking().SingleAsync(c => c.Id == SeedCityId);
        return new PlayerState(player.Platinum, player.Experience, player.Level, city.MobCamps.ToList());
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

    /// <summary>Задать награду моба из теста: значения синтетические, не баланс.</summary>
    private async Task SetMobRewardsAsync(int experience, int platinum)
    {
        await using var context = _db.CreateContext();
        var city = await context.Cities.SingleAsync(c => c.Id == SeedCityId);
        var mob = city.MobCamps.Single(m => m.Id == TestSeed.MobId);

        mob.RewardExp = experience;
        mob.RewardMinPlatinum = platinum;
        mob.RewardMaxPlatinum = platinum;

        context.Entry(city).Property(c => c.MobCamps).IsModified = true;
        await context.SaveChangesAsync();
    }

    private async Task SetMobHealthAsync(int health)
    {
        await using var context = _db.CreateContext();
        var city = await context.Cities.SingleAsync(c => c.Id == SeedCityId);
        var mob = city.MobCamps.Single(m => m.Id == TestSeed.MobId);

        mob.Health = health;
        mob.MaxHealth = health;

        context.Entry(city).Property(c => c.MobCamps).IsModified = true;
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Имитация сбоя БД на стороне игрока: реальный триггер PostgreSQL, а не подмена
    /// сервиса в памяти. Нужен, чтобы проверить откат уже изменённого моба.
    /// </summary>
    private async Task InstallFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION test_s14_fail_player_update() RETURNS trigger
            LANGUAGE plpgsql AS $s14$
            BEGIN
                RAISE EXCEPTION 'S14: simulated failure when saving player';
            END
            $s14$
            """);

        await context.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER test_s14_fail_player_update
            BEFORE UPDATE ON "Players"
            FOR EACH ROW
            WHEN (OLD."Id" = '{TestSeed.PlayerId}')
            EXECUTE FUNCTION test_s14_fail_player_update()
            """);
    }

    private async Task DropFailingPlayerUpdateTriggerAsync()
    {
        await using var context = _db.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """DROP TRIGGER IF EXISTS test_s14_fail_player_update ON "Players" """);
        await context.Database.ExecuteSqlRawAsync(
            "DROP FUNCTION IF EXISTS test_s14_fail_player_update()");
    }
}
