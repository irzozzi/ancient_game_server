using AncientServer.Controllers;
using AncientServer.Models.DTOs;

namespace AncientServer.Tests;

/// <summary>
/// Административные операции промокодов закрыты (задача S01): ответ 403
/// возвращается до обращения к БД. Настоящий административный доступ — отдельная задача O01.
/// </summary>
public class PromoAdminAccessTests
{
    [Fact]
    public async Task Create_Returns403_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = new PromoController(context);

        var result = await controller.Create(new CreatePromoRequest
        {
            Code = "TESTCODE",
            RewardExperience = 1000
        });

        Assert.Equal(403, TestResponse.StatusCodeOf(result));
        Assert.Contains("временно недоступны", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public async Task List_Returns403_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = new PromoController(context);

        var result = await controller.List();

        Assert.Equal(403, TestResponse.StatusCodeOf(result));
        Assert.Contains("временно недоступны", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Deactivate_Returns403_WithoutTouchingDatabase()
    {
        using var context = TestDb.CreateContext();
        var controller = new PromoController(context);

        var result = await controller.Deactivate("00000000-0000-0000-0000-000000000000");

        Assert.Equal(403, TestResponse.StatusCodeOf(result));
        Assert.Contains("временно недоступны", TestResponse.JsonOf(result).GetProperty("error").GetString());
    }
}
