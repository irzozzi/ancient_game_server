using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class GuildAssistanceTests(PostgresFixture fixture)
{
    [PostgresFact]
    public async Task Help_IsOncePerHelper_AndCannotCrossGuildOrHelpSelf()
    {
        await fixture.ResetAsync();
        var now = DateTime.UtcNow;
        string operationId;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db, TestSeed.PlayerId, "init", TimeProvider.System)).Code);
            db.Players.Add(new Player { Id = "helper", Username = "helper", CreatedAt = now, LastLogin = now });
            db.Players.Add(new Player { Id = "outsider", Username = "outsider", CreatedAt = now, LastLogin = now });
            db.Add(new Guild { Id = "help-guild", Name = "Help", CreatedAtUtc = now });
            db.Add(new GuildMembership { PlayerId = TestSeed.PlayerId, GuildId = "help-guild", Role = "leader" });
            db.Add(new GuildMembership { PlayerId = "helper", GuildId = "help-guild", Role = "member" });
            await db.SaveChangesAsync();
            var estate = await db.Estates.SingleAsync();
            var operation = new EstateOperation { OwnerId = TestSeed.PlayerId, EstateId = estate.Id, Kind = "build",
                TargetId = "storage", RoomKind = "storage", TargetLevel = 1, StartedAtUtc = now, ReadyAtUtc = now.AddHours(1), SnapshotJson = "{}" };
            db.Add(operation); await db.SaveChangesAsync(); operationId = operation.Id;
        }
        async Task<GuildHelpReply> Help(string helper)
        {
            await using var db = fixture.CreateContext();
            return await GuildAssistance.ExecuteAsync(db, helper, operationId, TimeProvider.System);
        }
        Assert.Equal("SELF_HELP_FORBIDDEN", (await Help(TestSeed.PlayerId)).Code);
        Assert.Equal("NOT_FOUND", (await Help("outsider")).Code);
        var replies = await Task.WhenAll(Help("helper"), Help("helper"));
        Assert.All(replies, x => Assert.Equal("OK", x.Code));
        Assert.Single(replies, x => x.Replayed);
        await using var check = fixture.CreateContext();
        Assert.Equal(now.AddHours(1).AddSeconds(-CompletionBalance.Data.GuildHelpSeconds).Ticks / 10,
            (await check.Set<EstateOperation>().SingleAsync()).ReadyAtUtc.Ticks / 10);
        Assert.Single(await check.CommandReceipts.Where(x => x.Scope == "guild.help.v1").ToListAsync());
    }
}
