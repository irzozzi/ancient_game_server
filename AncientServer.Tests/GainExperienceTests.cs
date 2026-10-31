using System.Reflection;
using AncientServer.Controllers;
using AncientServer.Models.DTOs;
using Microsoft.AspNetCore.Authorization;

namespace AncientServer.Tests;

/// <summary>
/// Прямое начисление опыта клиентом закрыто (задача S02): любой авторизованный
/// игрок получал произвольный Amount. Опыт начисляют только серверные сценарии.
/// </summary>
public class GainExperienceTests
{
    [Fact]
    public void GainExperience_Returns403_AndDoesNotGrantExperience()
    {
        using var context = TestDb.CreateContext();
        var controller = new GameController(context);

        var result = controller.GainExperience(new ExperienceRequest
        {
            PlayerId = "some-player",
            Amount = 999_999
        });

        Assert.Equal(403, TestResponse.StatusCodeOf(result));

        var body = TestResponse.JsonOf(result);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
    }

    [Fact]
    public void GainExperience_WithEmptyBody_Returns403_NotBadRequest()
    {
        using var context = TestDb.CreateContext();
        var controller = new GameController(context);

        var result = controller.GainExperience(null);

        Assert.Equal(403, TestResponse.StatusCodeOf(result));
    }

    [Fact]
    public void GainExperience_RequiresAuthorization()
    {
        var method = typeof(GameController).GetMethod(
            nameof(GameController.GainExperience),
            new[] { typeof(ExperienceRequest) });

        Assert.NotNull(method);
        Assert.NotEmpty(method!.GetCustomAttributes<AuthorizeAttribute>());
    }
}
