using AncientServer.Controllers;
using AncientServer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

// CODEX-REVIEW: GetCity must share the city lock used by attacks.
[Collection(PostgresFixture.CollectionName)]
public sealed class CityRespawnConcurrencyTests : IAsyncLifetime
{
    private readonly PostgresFixture _db;
    public CityRespawnConcurrencyTests(PostgresFixture db) => _db = db;
    public Task InitializeAsync() => _db.ResetAsync();
    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task GetCity_WaitsForWriter_AndRespawnsOnlyExpiredMobs()
    {
        await using var holder = _db.CreateContext();
        await using var transaction = await holder.Database.BeginTransactionAsync();
        await GatheringLock.LockCityAsync(holder, 1);
        var city = await holder.Cities.SingleAsync(c => c.Id == 1);
        var mob = Assert.Single(city.MobCamps);
        mob.IsAlive = false;
        mob.Health = 0;
        mob.RespawnTime = DateTime.UtcNow.AddMinutes(-1);
        holder.Entry(city).Property(c => c.MobCamps).IsModified = true;
        await holder.SaveChangesAsync();

        await using var reader = _db.CreateContext();
        var read = new GameController(reader).GetCity(1);
        try
        {
            Assert.NotSame(read, await Task.WhenAny(read, Task.Delay(500)));
        }
        finally
        {
            await transaction.CommitAsync();
        }
        Assert.IsType<OkObjectResult>(await read.WaitAsync(TimeSpan.FromSeconds(10)));

        await using var verify = _db.CreateContext();
        var saved = Assert.Single((await verify.Cities.SingleAsync(c => c.Id == 1)).MobCamps);
        Assert.True(saved.IsAlive);
        Assert.Equal(saved.MaxHealth, saved.Health);
        Assert.Null(saved.RespawnTime);
    }
}
