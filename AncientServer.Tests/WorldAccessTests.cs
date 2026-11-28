using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class WorldAccessTests(PostgresFixture fixture)
{
    [PostgresFact]
    public async Task CentralUnlockRequiresAllFourContinents_AndStaysOpenAfterLostCapture()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        for (int i = 2; i <= 4; i++) db.Continents.Add(new() { Id = i, Name = "starter" + i, IsStarter = true, IsAvailable = true });
        db.Continents.Add(new() { Id = 5, Name = "central", IsCentral = true, IsAvailable = false, LevelRequirement = 15 });
        for (int i = 1; i <= 4; i++) db.Cities.Add(new() { Id = 100 + i, ContinentId = i, Name = "center" + i, Level = 5, CastleOwnerGuildId = i < 4 ? "guild" : null });
        await db.SaveChangesAsync();
        Assert.False(await WorldAccess.OpenCentralIfReadyAsync(db, default));
        (await db.Cities.SingleAsync(x => x.Id == 104)).CastleOwnerGuildId = "guild";
        await db.SaveChangesAsync();
        Assert.True(await WorldAccess.OpenCentralIfReadyAsync(db, default));
        db.ChangeTracker.Clear();
        var central = await db.Continents.SingleAsync(x => x.Id == 5);
        Assert.False(WorldAccess.CanEnter(central, 14));
        Assert.True(WorldAccess.CanEnter(central, 15));
        (await db.Cities.SingleAsync(x => x.Id == 104)).CastleOwnerGuildId = null;
        await db.SaveChangesAsync();
        Assert.False(await WorldAccess.OpenCentralIfReadyAsync(db, default));
        await db.Entry(central).ReloadAsync();
        Assert.True(central.IsAvailable);
    }
}
