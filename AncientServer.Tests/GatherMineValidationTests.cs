using System.Security.Claims;
using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Models.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// Границы запроса добычи (задача S09): null-запрос, отсутствующее, нулевое и
/// отрицательное количество отклоняются до изменения состояния.
/// Контекст из <see cref="TestDb"/> намеренно ведёт на закрытый порт, поэтому
/// любое чтение или сохранение БД выбросило бы исключение: ответ 400 сам
/// доказывает, что игрок и шахта не читались и не менялись.
/// </summary>
public class GatherMineValidationTests
{
    private const string MineId = "mine-1";
    private const string PlayerId = "player-1";

    [Fact]
    public async Task GatherMine_WithNullRequest_Returns400_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context);

        // null! — модель связывания может передать null при пустом теле запроса.
        var result = await controller.GatherMine(MineId, null!);

        AssertBadRequestWithError(result, "Количество добычи должно быть положительным");
    }

    [Fact]
    public async Task GatherMine_WithMissingAmount_Returns400_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context);

        var result = await controller.GatherMine(MineId, new GatherMineRequest { PlayerId = PlayerId });

        AssertBadRequestWithError(result, "Количество добычи должно быть положительным");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1000)]
    [InlineData(int.MinValue)]
    public async Task GatherMine_WithNonPositiveAmount_Returns400_WithoutTouchingDatabase(int amount)
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context);

        var result = await controller.GatherMine(MineId, new GatherMineRequest
        {
            PlayerId = PlayerId,
            Amount = amount
        });

        AssertBadRequestWithError(result, "Количество добычи должно быть положительным");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(int.MaxValue)]
    public async Task GatherMine_WithPositiveAmount_PassesValidation_AndReachesDatabase(int amount)
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context);

        // Валидное количество не отклоняется: метод идёт дальше и упирается
        // в недоступную тестовую БД, а не возвращает 400/404.
        var exception = await Record.ExceptionAsync(() => controller.GatherMine(
            MineId,
            new GatherMineRequest { PlayerId = PlayerId, Amount = amount }));

        Assert.True(
            HasDatabaseFailure(exception),
            $"Ожидалась ошибка доступа к недоступной тестовой БД, получено: {exception}");
    }

    [Fact]
    public async Task GatherMine_WithoutPlayerClaim_Returns401_BeforeAmountValidation()
    {
        using var context = TestDb.CreateContext();
        var controller = CreateController(context, playerId: null);

        var result = await controller.GatherMine(MineId, new GatherMineRequest { Amount = -5 });

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        Assert.Equal(401, unauthorized.StatusCode);
    }

    private static GameController CreateController(AncientServer.Data.AncientGameContext context, string? playerId = PlayerId)
    {
        var identity = playerId == null
            ? new ClaimsIdentity()
            : new ClaimsIdentity(new[] { new Claim("playerId", playerId) }, "TestAuth");

        return new GameController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private static void AssertBadRequestWithError(IActionResult result, string expectedError)
    {
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(400, badRequest.StatusCode);

        // Тело читается через JsonDocument, чтобы проверка текста не зависела
        // от экранирования кириллицы сериализатором.
        var body = JsonDocument.Parse(JsonSerializer.Serialize(badRequest.Value)).RootElement;
        Assert.Equal(expectedError, body.GetProperty("error").GetString());
    }

    private static bool HasDatabaseFailure(Exception? exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is NpgsqlException) return true;
        }

        return false;
    }
}
