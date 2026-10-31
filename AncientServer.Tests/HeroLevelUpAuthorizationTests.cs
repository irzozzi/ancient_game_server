using System.Reflection;
using AncientServer.Controllers;
using AncientServer.Models.DTOs;
using Microsoft.AspNetCore.Authorization;

namespace AncientServer.Tests;

/// <summary>
/// H04: границы операции развития героя без обращения к БД. Контекст из <see cref="TestDb"/>
/// ведёт на закрытый порт, поэтому 401 сам доказывает, что запрос отклонён до чтения игрока
/// и героя (как в H03). Владелец задаётся только JWT-claim `playerId`
/// (HERO-OWNERSHIP §5 O-2); в запросе такого поля нет.
/// </summary>
public class HeroLevelUpAuthorizationTests
{
    [Fact]
    public async Task LevelUp_WithoutPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: null);

        var result = await controller.LevelUp(
            "0123456789abcdef0123456789abcdef",
            new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
        Assert.Contains("playerId", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public async Task LevelUp_WithEmptyPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: string.Empty);

        var result = await controller.LevelUp(
            "0123456789abcdef0123456789abcdef",
            new HeroLevelUpRequest { ExpectedLevel = 1 });

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
    }

    [Fact]
    public void LevelUpAction_DoesNotAcceptPlayerIdFromRequest()
    {
        var action = Assert.Single(
            typeof(HeroesController).GetMethods(BindingFlags.Public | BindingFlags.Instance),
            method => method.Name == nameof(HeroesController.LevelUp));

        Assert.Equal(
            new[] { "heroId", "request" },
            action.GetParameters().Select(parameter => parameter.Name).ToArray());
    }

    [Fact]
    public void RequestDto_ContainsOnlyExpectedLevel()
    {
        // В теле нет владельца, уровня «после» или цены: их назначает сервер.
        var properties = typeof(HeroLevelUpRequest).GetProperties()
            .Select(property => property.Name)
            .ToArray();

        Assert.Equal(new[] { "ExpectedLevel" }, properties);
    }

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
