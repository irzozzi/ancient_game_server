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
using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// H04: одна операция развития героя на изолированном PostgreSQL (S12).
///
/// Что доказывается (критерий H04):
/// <list type="bullet">
/// <item>списание атомарно: цена шага уходит из балансов вместе с уровнем одним коммитом;</item>
/// <item>владение: чужой герой неотличим от несуществующего (404, HERO-OWNERSHIP §5 O-3);</item>
/// <item>недостаток осколков или значков — отказ без частичного списания;</item>
/// <item>повтор запроса и параллельный запрос не списывают второй раз (ожидаемый уровень);</item>
/// <item>опыт игрока и героя не смешивается: Player.Level/Experience не меняются, герой растёт
/// ресурсами (HERO-OWNERSHIP §6.1, ловушка 10);</item>
/// <item>цена 101+ не подтверждена и не подставляется (Q2, редкость шаблона).</item>
/// </list>
///
/// Данные синтетические (`test-*`), это не контент и не баланс.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class HeroLevelUpTests : IAsyncLifetime
{
    private const string SecondPlayerId = "test-player-0005";
    private const string SecondPlayerUsername = "test_player_0005";
    private const string TemplateId = "heroes.hero.test-hero";
    private const int TemplateVersion = 3;
    private const string MissingHeroId = "ffffffffffffffffffffffffffffffff";

    private static readonly DateTime IssuedAtUtc = new(2026, 2, 2, 9, 0, 0, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public HeroLevelUpTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task LevelUp_From1To2_DeductsExactCost_AndKeepsPlayerExperience()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1, stars: 4);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 5, badges: 5, playerLevel: 7, playerExperience: 42);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(200, TestResponse.StatusCodeOf(result));
        var json = TestResponse.JsonOf(result);
        Assert.Equal(2, json.GetProperty("hero").GetProperty("level").GetInt32());
        Assert.Equal(4, json.GetProperty("hero").GetProperty("stars").GetInt32());

        var cost = json.GetProperty("cost");
        Assert.Equal(1, cost.GetProperty("shardTier").GetInt32());
        Assert.Equal(1, cost.GetProperty("shards").GetInt32());
        Assert.Equal(1, cost.GetProperty("badges").GetInt32());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.NotNull(state);
        Assert.Equal(2, state!.Level);
        Assert.Equal(4, state.Stars);
        Assert.Equal(4, state.Tier1);
        Assert.Equal(4, state.Badges);
        Assert.Equal(0, state.Tier2);
        Assert.Equal(0, state.Tier3);
        Assert.Equal(0, state.Tier4);
        Assert.Equal(0, state.Tier5);
        Assert.Equal(0, state.Tier6);

        // Опыт игрока и героя не смешивается: поля игрока не тронуты.
        Assert.Equal(7, state.PlayerLevel);
        Assert.Equal(42, state.PlayerExperience);
    }

    [PostgresFact]
    public async Task LevelUp_TierBoundary_ChargesSecondTierShards()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 20);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 100, tier2: 100, badges: 100);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 20 });

        Assert.Equal(200, TestResponse.StatusCodeOf(result));
        var cost = TestResponse.JsonOf(result).GetProperty("cost");
        Assert.Equal(2, cost.GetProperty("shardTier").GetInt32());
        Assert.Equal(4, cost.GetProperty("shards").GetInt32());
        Assert.Equal(11, cost.GetProperty("badges").GetInt32());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.NotNull(state);
        Assert.Equal(21, state!.Level);
        Assert.Equal(100, state.Tier1); // осколки другого тира не расходуются
        Assert.Equal(96, state.Tier2);
        Assert.Equal(89, state.Badges);
    }

    [PostgresFact]
    public async Task InsufficientShards_Rejects_WithoutPartialDeduction()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 0, badges: 10);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(409, TestResponse.StatusCodeOf(result));
        var json = TestResponse.JsonOf(result);
        Assert.Equal("INSUFFICIENT_RESOURCES", json.GetProperty("code").GetString());
        Assert.Equal(1, json.GetProperty("required").GetProperty("shards").GetInt32());
        Assert.Equal(0, json.GetProperty("available").GetProperty("shards").GetInt32());
        Assert.Equal(10, json.GetProperty("available").GetProperty("badges").GetInt32());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.NotNull(state);
        Assert.Equal(1, state!.Level);
        Assert.Equal(0, state.Tier1);
        Assert.Equal(10, state.Badges);
    }

    [PostgresFact]
    public async Task InsufficientBadges_Rejects_WithoutDeductingShards()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 0);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(409, TestResponse.StatusCodeOf(result));
        var json = TestResponse.JsonOf(result);
        Assert.Equal("INSUFFICIENT_RESOURCES", json.GetProperty("code").GetString());
        Assert.Equal(10, json.GetProperty("available").GetProperty("shards").GetInt32());
        Assert.Equal(0, json.GetProperty("available").GetProperty("badges").GetInt32());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.NotNull(state);
        Assert.Equal(1, state!.Level);
        Assert.Equal(10, state.Tier1);
        Assert.Equal(0, state.Badges);
    }

    [PostgresFact]
    public async Task RepeatedRequest_IsRejected_AndChargesOnlyOnce()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 10);

        await using (var context = _db.CreateContext())
        {
            var first = await CreateController(context, TestSeed.PlayerId)
                .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });
            Assert.Equal(200, TestResponse.StatusCodeOf(first));
        }

        await using (var context = _db.CreateContext())
        {
            // Тот же запрос повторно: клиент всё ещё ожидает уровень 1.
            var second = await CreateController(context, TestSeed.PlayerId)
                .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

            Assert.Equal(409, TestResponse.StatusCodeOf(second));
            var json = TestResponse.JsonOf(second);
            Assert.Equal("LEVEL_MISMATCH", json.GetProperty("code").GetString());
            Assert.Equal(2, json.GetProperty("currentLevel").GetInt32());
        }

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.NotNull(state);
        Assert.Equal(2, state!.Level);          // второй шаг не выполнен
        Assert.Equal(9, state.Tier1);          // и не списан
        Assert.Equal(9, state.Badges);
    }

    [PostgresFact]
    public async Task ForeignHero_IsNotFound_AndDoesNotRevealOwnership()
    {
        await AddSecondPlayerAsync();
        var foreignHeroId = await CreateHeroAsync(SecondPlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 10);

        await using var context = _db.CreateContext();
        var controller = CreateController(context, TestSeed.PlayerId);

        var foreign = await controller.LevelUp(foreignHeroId, new HeroLevelUpRequest { ExpectedLevel = 1 });
        var missing = await controller.LevelUp(MissingHeroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(404, TestResponse.StatusCodeOf(foreign));
        Assert.Equal(404, TestResponse.StatusCodeOf(missing));

        // Тела неотличимы: по ответу нельзя узнать, существует ли чужой герой.
        var foreignJson = TestResponse.JsonOf(foreign).GetRawText();
        Assert.Equal(TestResponse.JsonOf(missing).GetRawText(), foreignJson);
        Assert.DoesNotContain(foreignHeroId, foreignJson, StringComparison.Ordinal);
        Assert.DoesNotContain(SecondPlayerId, foreignJson, StringComparison.Ordinal);

        var state = await ReadStateAsync(SecondPlayerId, foreignHeroId);
        Assert.NotNull(state);
        Assert.Equal(1, state!.Level);

        var ownWallet = await ReadStateAsync(TestSeed.PlayerId, heroId: null);
        Assert.NotNull(ownWallet);
        Assert.Equal(10, ownWallet!.Tier1);
        Assert.Equal(10, ownWallet.Badges);
    }

    [PostgresFact]
    public async Task Level101_CostIsUnresolved_AndNothingIsCharged()
    {
        // До 100 цена подтверждена, с 101 нужны фрагменты по редкости шаблона (Q2).
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 100);
        await SetWalletAsync(TestSeed.PlayerId, tier5: 1000, badges: 1000);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 100 });

        Assert.Equal(409, TestResponse.StatusCodeOf(result));
        Assert.Equal("LEVEL_COST_UNRESOLVED", TestResponse.JsonOf(result).GetProperty("code").GetString());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.Equal(100, state!.Level);
        Assert.Equal(1000, state.Tier5);
        Assert.Equal(1000, state.Badges);
    }

    [PostgresFact]
    public async Task MissingExpectedLevel_IsRejected_WithoutReadingOrCharging()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 10);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = null });

        Assert.Equal(400, TestResponse.StatusCodeOf(result));
        Assert.Equal("EXPECTED_LEVEL_INVALID", TestResponse.JsonOf(result).GetProperty("code").GetString());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.Equal(1, state!.Level);
        Assert.Equal(10, state.Tier1);
        Assert.Equal(10, state.Badges);
    }

    [PostgresFact]
    public async Task ConcurrentRequests_ChargeOnlyOnce_AndLevelOnce()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 10);

        await using var firstContext = _db.CreateContext();
        await using var secondContext = _db.CreateContext();

        var first = CreateController(firstContext, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });
        var second = CreateController(secondContext, TestSeed.PlayerId)
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        var results = await Task.WhenAll(first, second);

        var statusCodes = results.Select(TestResponse.StatusCodeOf).OrderBy(code => code).ToArray();
        Assert.Equal(new[] { 200, 409 }, statusCodes);

        var rejected = results.Single(result => TestResponse.StatusCodeOf(result) == 409);
        Assert.Equal("LEVEL_MISMATCH", TestResponse.JsonOf(rejected).GetProperty("code").GetString());

        var state = await ReadStateAsync(TestSeed.PlayerId, heroId);
        Assert.Equal(2, state!.Level);
        Assert.Equal(9, state.Tier1);
        Assert.Equal(9, state.Badges);
    }

    [PostgresFact]
    public async Task NegativeBalance_IsRejectedByDatabaseConstraint()
    {
        await SetWalletAsync(TestSeed.PlayerId, badges: 1);

        await using var context = _db.CreateContext();

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            context.Database.ExecuteSqlRawAsync(
                "UPDATE \"PlayerHeroLevelResources\" SET \"Badges\" = -1 WHERE \"PlayerId\" = {0}",
                TestSeed.PlayerId));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    [PostgresFact]
    public async Task UnknownPlayerInToken_Returns404()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, level: 1);
        await SetWalletAsync(TestSeed.PlayerId, tier1: 10, badges: 10);

        await using var context = _db.CreateContext();
        var result = await CreateController(context, "test-player-9999")
            .LevelUp(heroId, new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(404, TestResponse.StatusCodeOf(result));
        Assert.Equal("Игрок не найден", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    private async Task<string> CreateHeroAsync(string playerId, int level, int stars = 1)
    {
        await using var context = _db.CreateContext();

        var created = PlayerHeroOwnership.Create(
            context, playerId, TemplateId, TemplateVersion, stars, IssuedAtUtc);
        Assert.True(created.Succeeded);

        created.Hero!.Level = level;
        await context.SaveChangesAsync();

        return created.Hero.Id;
    }

    private async Task AddSecondPlayerAsync()
    {
        await using var context = _db.CreateContext();

        context.Players.Add(new Player
        {
            Id = SecondPlayerId,
            Username = SecondPlayerUsername,
            PasswordHash = "TEST-ONLY-NOT-A-HASH",
            ContinentId = 1,
            CityId = 1,
            CreatedAt = IssuedAtUtc.AddDays(-1),
            LastLogin = IssuedAtUtc.AddDays(-1),
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = 0,
            SpiritEnergy = 0,
            Language = "ru"
        });

        await context.SaveChangesAsync();
    }

    private async Task SetWalletAsync(
        string playerId,
        int tier1 = 0,
        int tier2 = 0,
        int tier3 = 0,
        int tier4 = 0,
        int tier5 = 0,
        int tier6 = 0,
        int badges = 0,
        int playerLevel = 1,
        int playerExperience = 0)
    {
        await using var context = _db.CreateContext();

        var player = await context.Players.SingleAsync(p => p.Id == playerId);
        player.Level = playerLevel;
        player.Experience = playerExperience;

        var resources = await context.PlayerHeroLevelResources
            .SingleOrDefaultAsync(r => r.PlayerId == playerId);
        if (resources is null)
        {
            resources = new PlayerHeroLevelResources { PlayerId = playerId };
            context.PlayerHeroLevelResources.Add(resources);
        }

        resources.ShardsTier1 = tier1;
        resources.ShardsTier2 = tier2;
        resources.ShardsTier3 = tier3;
        resources.ShardsTier4 = tier4;
        resources.ShardsTier5 = tier5;
        resources.ShardsTier6 = tier6;
        resources.Badges = badges;

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Снимок состояния: герой (если <paramref name="heroId"/> задан) и кошелёк владельца.
    /// Возвращает null, если герой не найден у этого владельца.
    /// </summary>
    private async Task<WalletState?> ReadStateAsync(string playerId, string? heroId)
    {
        await using var context = _db.CreateContext();

        var player = await context.Players.AsNoTracking().SingleAsync(p => p.Id == playerId);

        var resources = await context.PlayerHeroLevelResources.AsNoTracking()
            .SingleOrDefaultAsync(r => r.PlayerId == playerId);

        int level = 0;
        int stars = 0;

        if (heroId is not null)
        {
            var hero = await context.PlayerHeroes.AsNoTracking()
                .SingleOrDefaultAsync(h => h.Id == heroId && h.PlayerId == playerId);
            if (hero is null) return null;

            level = hero.Level;
            stars = hero.Stars;
        }

        return new WalletState(
            Level: level,
            Stars: stars,
            Tier1: resources?.ShardsTier1 ?? 0,
            Tier2: resources?.ShardsTier2 ?? 0,
            Tier3: resources?.ShardsTier3 ?? 0,
            Tier4: resources?.ShardsTier4 ?? 0,
            Tier5: resources?.ShardsTier5 ?? 0,
            Tier6: resources?.ShardsTier6 ?? 0,
            Badges: resources?.Badges ?? 0,
            PlayerLevel: player.Level,
            PlayerExperience: player.Experience);
    }

    private static HeroesController CreateController(AncientGameContext context, string? playerId)
    {
        var identity = string.IsNullOrEmpty(playerId)
            ? new ClaimsIdentity()
            : new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        return new HeroesController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = httpContext
            }
        };
    }

    private sealed record WalletState(
        int Level,
        int Stars,
        int Tier1,
        int Tier2,
        int Tier3,
        int Tier4,
        int Tier5,
        int Tier6,
        int Badges,
        int PlayerLevel,
        int PlayerExperience);
}
