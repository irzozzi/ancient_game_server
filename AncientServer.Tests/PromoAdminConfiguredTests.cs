using System.Security.Claims;
using AncientServer.Controllers;
using AncientServer.Models.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class PromoAdminConfiguredTests(PostgresFixture fixture)
{
    [PostgresFact]
    public async Task OnlyConfiguredAuthenticatedOwnerCanCreateAndDeactivate()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["AdminPlayerIds:0"] = TestSeed.PlayerId }).Build();
        var controller = new PromoController(db, configuration)
        { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new(new ClaimsIdentity(
            new[] { new Claim("playerId", TestSeed.PlayerId) }, "test")) } } };
        Assert.IsType<BadRequestObjectResult>(await controller.Create(new CreatePromoRequest { Code = "NEGATIVE", RewardPlatinum = -1 }));
        Assert.IsType<OkObjectResult>(await controller.Create(new CreatePromoRequest { Code = "ADMIN-TEST", RewardPlatinum = 20 }));
        var promo = await db.PromoCodes.SingleAsync(x => x.Code == "ADMIN-TEST");
        Assert.IsType<OkObjectResult>(await controller.Deactivate(promo.Id));
        Assert.False(promo.IsActive);
        controller.ControllerContext.HttpContext.User = new(new ClaimsIdentity(new[] { new Claim("playerId", "outsider"), new Claim(ClaimTypes.Role, "admin") }, "test"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(await controller.List()).StatusCode);
    }
}
