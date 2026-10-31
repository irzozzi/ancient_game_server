using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Models.DTOs;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Tests;

/// <summary>
/// H03: чтение собственных героев по JWT на изолированном PostgreSQL (S12).
///
/// Что доказывается (критерий H03):
/// <list type="bullet">
/// <item>список фильтруется по владельцу из claim, а `playerId` в query игнорируется
/// (HERO-OWNERSHIP §5 O-2, O-3);</item>
/// <item>чужой ID и несуществующий ID дают одинаковый 404 без признака владения (§10 E6);</item>
/// <item>DTO содержит только поля экземпляра и не раскрывает владельца и служебные данные.</item>
/// </list>
///
/// Данные синтетические (`test-*`), это не контент и не баланс.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class HeroesApiOwnershipTests : IAsyncLifetime
{
    private const string SecondPlayerId = "test-player-0004";
    private const string SecondPlayerUsername = "test_player_0004";
    private const string TemplateId = "heroes.hero.test-hero";
    private const int TemplateVersion = 3;
    private const string MissingHeroId = "ffffffffffffffffffffffffffffffff";

    private static readonly DateTime OwnIssuedAtUtc = new(2026, 2, 2, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ForeignIssuedAtUtc = new(2026, 2, 3, 9, 0, 0, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public HeroesApiOwnershipTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task GetMyHeroes_ReturnsOnlyCallersHeroes_AndIgnoresPlayerIdQuery()
    {
        var ownHeroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 4, OwnIssuedAtUtc);
        await AddSecondPlayerAsync();
        var foreignHeroId = await CreateHeroAsync(SecondPlayerId, stars: 2, ForeignIssuedAtUtc);

        await using var context = _db.CreateContext();

        // Query намеренно просит героев другого игрока: владелец берётся только из claim.
        var controller = CreateController(
            context, TestSeed.PlayerId, $"?playerId={SecondPlayerId}");

        var result = await controller.GetMyHeroes();

        Assert.Equal(200, TestResponse.StatusCodeOf(result));

        var json = TestResponse.JsonOf(result);
        var heroes = json.GetProperty("heroes");
        Assert.Equal(1, heroes.GetArrayLength());

        var hero = heroes[0];
        Assert.Equal(ownHeroId, hero.GetProperty("id").GetString());
        Assert.Equal(TemplateId, hero.GetProperty("templateId").GetString());
        Assert.Equal(TemplateVersion, hero.GetProperty("templateVersion").GetInt32());
        Assert.Equal(1, hero.GetProperty("level").GetInt32());
        Assert.Equal(4, hero.GetProperty("stars").GetInt32());
        Assert.Equal(OwnIssuedAtUtc, hero.GetProperty("createdAtUtc").GetDateTime());

        var raw = json.GetRawText();
        Assert.DoesNotContain(foreignHeroId, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(SecondPlayerId, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(TestSeed.PlayerId, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("playerId", raw, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task GetMyHero_ReturnsOwnHero_WithLimitedDtoShape()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 3, OwnIssuedAtUtc);

        await using var context = _db.CreateContext();
        var controller = CreateController(context, TestSeed.PlayerId);

        var result = await controller.GetMyHero(heroId);

        Assert.Equal(200, TestResponse.StatusCodeOf(result));

        var dto = Assert.IsType<PlayerHeroDto>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(heroId, dto.Id);
        Assert.Equal(TemplateId, dto.TemplateId);
        Assert.Equal(TemplateVersion, dto.TemplateVersion);
        Assert.Equal(1, dto.Level);
        Assert.Equal(3, dto.Stars);
        Assert.Equal(OwnIssuedAtUtc, dto.CreatedAtUtc);

        var json = TestResponse.JsonOf(result);
        Assert.Equal(
            new[] { "createdAtUtc", "id", "level", "stars", "templateId", "templateVersion" },
            json.EnumerateObject().Select(p => p.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());

        var raw = json.GetRawText();
        Assert.DoesNotContain(TestSeed.PlayerId, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("playerId", raw, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task GetMyHero_ForForeignAndMissingId_ReturnsSame404_WithoutRevealingOwnership()
    {
        var ownHeroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 2, OwnIssuedAtUtc);
        await AddSecondPlayerAsync();
        var foreignHeroId = await CreateHeroAsync(SecondPlayerId, stars: 2, ForeignIssuedAtUtc);

        await using var context = _db.CreateContext();
        var ownerController = CreateController(context, TestSeed.PlayerId);
        var foreignController = CreateController(context, SecondPlayerId);

        var foreign = await ownerController.GetMyHero(foreignHeroId);
        var missing = await ownerController.GetMyHero(MissingHeroId);

        Assert.Equal(404, TestResponse.StatusCodeOf(foreign));
        Assert.Equal(404, TestResponse.StatusCodeOf(missing));

        // Тело не должно отличаться: иначе по ответу можно узнать, существует ли чужой герой.
        var foreignJson = TestResponse.JsonOf(foreign).GetRawText();
        Assert.Equal(TestResponse.JsonOf(missing).GetRawText(), foreignJson);
        Assert.DoesNotContain(foreignHeroId, foreignJson, StringComparison.Ordinal);
        Assert.DoesNotContain(SecondPlayerId, foreignJson, StringComparison.Ordinal);

        // Обратная проверка: владелец героя не получает чужого героя по своему claim.
        var reverse = await foreignController.GetMyHero(ownHeroId);
        Assert.Equal(404, TestResponse.StatusCodeOf(reverse));
    }

    [PostgresFact]
    public async Task GetMyHeroes_ForPlayerWithoutHeroes_ReturnsEmptyList()
    {
        await CreateHeroAsync(TestSeed.PlayerId, stars: 1, OwnIssuedAtUtc);
        await AddSecondPlayerAsync();

        await using var context = _db.CreateContext();
        var controller = CreateController(context, SecondPlayerId);

        var result = await controller.GetMyHeroes();

        Assert.Equal(200, TestResponse.StatusCodeOf(result));
        Assert.Equal(0, TestResponse.JsonOf(result).GetProperty("heroes").GetArrayLength());
    }


    private async Task<string> CreateHeroAsync(string playerId, int stars, DateTime issuedAtUtc)
    {
        await using var context = _db.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, playerId, TemplateId, TemplateVersion, stars, issuedAtUtc);

        Assert.True(result.Succeeded);
        await context.SaveChangesAsync();

        return result.Hero!.Id;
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
            CreatedAt = OwnIssuedAtUtc.AddDays(-1),
            LastLogin = OwnIssuedAtUtc.AddDays(-1),
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = 0,
            SpiritEnergy = 0,
            Language = "ru"
        });

        await context.SaveChangesAsync();
    }

    private static HeroesController CreateController(
        AncientGameContext context,
        string? playerId,
        string? queryString = null)
    {
        var identity = string.IsNullOrEmpty(playerId)
            ? new ClaimsIdentity()
            : new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        if (queryString != null)
        {
            httpContext.Request.QueryString = new QueryString(queryString);
        }

        return new HeroesController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = httpContext
            }
        };
    }
}
