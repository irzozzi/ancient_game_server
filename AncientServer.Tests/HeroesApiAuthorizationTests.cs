using System.Reflection;
using AncientServer.Controllers;
using AncientServer.Models.DTOs;
using Microsoft.AspNetCore.Authorization;

namespace AncientServer.Tests;

/// <summary>
/// H03: границы нового API героев без обращения к БД. Контекст из <see cref="TestDb"/>
/// ведёт на закрытый порт, поэтому ответ 401 сам доказывает, что запрос отклонён до
/// чтения игрока и героев. Настоящая проверка JWT выполняется фильтром
/// <see cref="AuthorizeAttribute"/>; здесь дополнительно фиксируется, что контроллер
/// защищён целиком и ни одно действие не принимает `playerId` из запроса
/// (HERO-OWNERSHIP §5 O-2).
/// </summary>
public class HeroesApiAuthorizationTests
{
    [Fact]
    public async Task GetMyHeroes_WithoutPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: null);

        var result = await controller.GetMyHeroes();

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
        Assert.Contains("playerId", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public async Task GetMyHeroes_WithEmptyPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: string.Empty);

        var result = await controller.GetMyHeroes();

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
    }

    [Fact]
    public async Task GetMyHero_WithoutPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: null);

        var result = await controller.GetMyHero("0123456789abcdef0123456789abcdef");

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
        Assert.Contains("playerId", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public void Controller_IsProtectedByAuthorizeAttribute()
    {
        // Маршруты закрыты на уровне контроллера, а не только отдельных действий:
        // будущий метод не станет публичным по недосмотру.
        Assert.NotNull(typeof(HeroesController).GetCustomAttribute<AuthorizeAttribute>());
    }

    [Fact]
    public void Actions_DoNotAcceptPlayerIdFromRequest()
    {
        // Подмена владельца возможна только если действие принимает playerId из запроса.
        // Список не принимает параметров, одиночное чтение — только ID героя.
        var list = SingleAction(nameof(HeroesController.GetMyHeroes));
        Assert.Empty(list.GetParameters());

        var single = SingleAction(nameof(HeroesController.GetMyHero));
        Assert.Equal(new[] { "heroId" }, single.GetParameters().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void PlayerHeroDto_ExposesOnlyInstanceFields()
    {
        // Ограниченный DTO: ни владельца, ни служебных полей. Точный набор фиксируется,
        // чтобы новое внутреннее поле не появилось в ответе незаметно.
        var properties = typeof(PlayerHeroDto).GetProperties()
            .Select(p => p.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[] { "CreatedAtUtc", "Id", "Level", "Stars", "TemplateId", "TemplateVersion" },
            properties);
    }

    private static MethodInfo SingleAction(string name) =>
        Assert.Single(
            typeof(HeroesController).GetMethods(BindingFlags.Public | BindingFlags.Instance),
            method => method.Name == name);

    private static HeroesController CreateController(
        AncientServer.Data.AncientGameContext context,
        string? playerId)
    {
        var identity = string.IsNullOrEmpty(playerId)
            ? new System.Security.Claims.ClaimsIdentity()
            : new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("playerId", playerId) },
                "TestAuth");

        var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(identity)
        };

        return new HeroesController(context)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = httpContext
            }
        };
    }
}
