using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Tests;

/// <summary>
/// E02-03: границы API выдачи без обращения к БД. Контекст из <see cref="TestDb"/>
/// ведёт на закрытый порт, поэтому 401/400 доказывают отказ до чтения игрока.
/// Владелец берётся только из claim `playerId`; действие не принимает его из запроса.
/// </summary>
public class EstateProvisioningApiTests
{
    [Fact]
    public async Task Provision_WithoutPlayerIdClaim_Returns401_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: null);

        var result = await controller.Provision(new ProvisionEstateRequest { CommandId = "test-command" });

        Assert.Equal(401, TestResponse.StatusCodeOf(result));
        Assert.Contains("playerId", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Provision_InvalidCommandId_Returns400_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, TestSeed.PlayerId);

        var result = await controller.Provision(new ProvisionEstateRequest { CommandId = " " });

        Assert.Equal(400, TestResponse.StatusCodeOf(result));
        Assert.Equal("INVALID_REQUEST", TestResponse.JsonOf(result).GetProperty("code").GetString());
    }

    [Fact]
    public void Controller_IsProtectedByAuthorizeAttribute()
    {
        Assert.NotNull(typeof(EstateController).GetCustomAttribute<AuthorizeAttribute>());
    }

    [Fact]
    public void Action_DoesNotAcceptPlayerIdFromRequest()
    {
        var action = typeof(EstateController).GetMethod(nameof(EstateController.Provision));
        Assert.NotNull(action);
        Assert.DoesNotContain(action!.GetParameters(),
            parameter => string.Equals(parameter.Name, "playerId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RequestDto_RejectsUnknownFields()
    {
        var json = """{"commandId":"c-1","playerId":"someone-else"}""";

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ProvisionEstateRequest>(json));
    }

    private static EstateController CreateController(AncientServer.Data.AncientGameContext context, string? playerId) =>
        new(context)
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = playerId is null
                        ? new ClaimsPrincipal(new ClaimsIdentity())
                        : new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim("playerId", playerId) }, "test"))
                }
            }
        };
}
