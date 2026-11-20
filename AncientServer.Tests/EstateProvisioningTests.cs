using System.Security.Claims;
using AncientServer.Controllers;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// E02-03: однократная выдача стартового поместья на изолированном PostgreSQL (S12).
///
/// Проверяются критерии карточки: новый владелец получает готовое Капище 1, балансы
/// 1000/1000/100, один отряд и строительный слот; повтор и конкурентная выдача не дают
/// второго эффекта; сбой откатывает всё; чужие поместья не видны; заработанный баланс
/// сохраняется. Данные синтетические (`test-*`), не игровой баланс.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public sealed class EstateProvisioningTests : IAsyncLifetime
{
    private const string OwnerId = "test-provision-owner";
    private const string OwnerUsername = "test_provision_owner";
    private const string OtherOwnerId = "test-provision-other";
    private const string OtherUsername = "test_provision_other";

    private static readonly DateTime ClockNow = new(2026, 11, 20, 9, 30, 0, DateTimeKind.Utc);

    private readonly PostgresFixture _db;
    private readonly Clock _clock = new(ClockNow);

    public EstateProvisioningTests(PostgresFixture db) => _db = db;

    public Task InitializeAsync() => _db.ResetAsync();

    public async Task DisposeAsync()
    {
        await DropFailureTriggerAsync();
        await _db.ResetAsync();
    }

    [PostgresFact]
    public async Task NewOwner_GetsCompleteStartingEstate_AndExactlyOneGrant()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);

        var reply = await ProvisionAsync("test-provision-1");

        Assert.Equal("OK", reply.Code);
        Assert.False(reply.Replayed);
        var view = Assert.IsType<EstateProvisionView>(reply.View);
        Assert.Equal(EstateProvisioning.KapishcheSlotId, view.KapishcheSlotId);
        Assert.Equal(1, view.KapishcheLevel);
        Assert.Equal(1000, view.Platinum);
        Assert.Equal(1000, view.SpiritEnergy);
        Assert.Equal(100, view.DonationCoins);
        Assert.Equal(ClockNow, view.IssuedAtUtc);
        Assert.Equal(EstateProvisioning.StartStatePolicy, view.StartStatePolicy);
        Assert.Equal(EstateProvisioning.StartStateVersion, view.StartStateVersion);

        await using var db = _db.CreateContext();

        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal(1000, player.Platinum);
        Assert.Equal(1000, player.SpiritEnergy);
        Assert.Equal(100, player.DonationCoins);

        var estate = await db.Estates
            .Include(e => e.Rooms)
            .Include(e => e.BuildSlot)
            .SingleAsync(e => e.OwnerId == OwnerId);
        Assert.Equal(view.EstateId, estate.Id);
        Assert.Equal(ClockNow, estate.CreatedAtUtc);

        var room = Assert.Single(estate.Rooms);
        Assert.Equal(view.KapishcheRoomId, room.Id);
        Assert.Equal(EstateProvisioning.KapishcheSlotId, room.SlotId);
        Assert.Equal(EstateProvisioning.KapishcheKind, room.Kind);
        Assert.Equal(1, room.Level);
        Assert.NotNull(estate.BuildSlot);
        Assert.Equal(estate.Id, estate.BuildSlot!.EstateId);

        var squad = await db.Squads.SingleAsync(s => s.PlayerId == OwnerId);
        Assert.Equal(view.SquadId, squad.Id);

        var receipt = await db.CommandReceipts.SingleAsync(
            r => r.OwnerId == OwnerId && r.Scope == EstateProvisioning.CommandScope);
        Assert.Equal("test-provision-1", receipt.CommandId);
        Assert.Equal(EstateProvisioning.Fingerprint, receipt.Fingerprint);
        Assert.Equal(estate.Id, receipt.OperationId);
        Assert.Equal(200, receipt.ResponseStatus);
        Assert.False(string.IsNullOrWhiteSpace(receipt.ResponseJson));

        // Владение: своё видно, чужого у другого владельца нет.
        Assert.NotNull(await EstateOwnership.FindOwnedAsync(db, OwnerId, estate.Id));
        Assert.Null(await EstateOwnership.FindOwnedAsync(db, OtherOwnerId, estate.Id));
        Assert.Empty(await EstateOwnership.ListOwnedAsync(db, OtherOwnerId));
    }

    [PostgresFact]
    public async Task Repeat_SameCommandId_ReturnsStoredResponse_WithoutResettingBalances()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        var first = await ProvisionAsync("test-provision-replay");
        Assert.Equal("OK", first.Code);

        // Игрок потратил часть наград после выдачи: replay не должен вернуть стартовые суммы.
        await SetBalancesAsync(500, 7, 3);
        _clock.Advance(TimeSpan.FromHours(2));

        var second = await ProvisionAsync("test-provision-replay");

        Assert.Equal("OK", second.Code);
        Assert.True(second.Replayed);
        Assert.Equal(first.View!.EstateId, second.View!.EstateId);
        Assert.Equal(first.View.KapishcheRoomId, second.View.KapishcheRoomId);
        Assert.Equal(first.View.SquadId, second.View.SquadId);

        await using var db = _db.CreateContext();
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((500, 7, 3), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
        Assert.Equal(1, await db.Estates.CountAsync());
        Assert.Equal(1, await db.Rooms.CountAsync());
        Assert.Equal(1, await db.Squads.CountAsync());
        Assert.Equal(1, await db.CommandReceipts.CountAsync());
    }

    [PostgresFact]
    public async Task Repeat_SameCommandId_WithDifferentFingerprint_IsRejectedWithoutEffect()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        Assert.Equal("OK", (await ProvisionAsync("test-provision-fingerprint")).Code);

        // Имитируем повреждённую/чужую квитанцию: тот же ключ, другой отпечаток.
        await using (var db = _db.CreateContext())
        {
            var receipt = await db.CommandReceipts.SingleAsync();
            receipt.Fingerprint = new string('a', 64);
            await db.SaveChangesAsync();
        }

        var reply = await ProvisionAsync("test-provision-fingerprint");

        Assert.Equal("COMMAND_REUSED", reply.Code);
        await using var check = _db.CreateContext();
        Assert.Equal(1, await check.Estates.CountAsync());
        Assert.Equal(1, await check.Squads.CountAsync());
        Assert.Equal(1, await check.CommandReceipts.CountAsync());
        var player = await check.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((1000, 1000, 100), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task DifferentCommandId_AfterGrant_ReturnsAlreadyClaimed_AndDoesNotTouchBalances()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        Assert.Equal("OK", (await ProvisionAsync("test-provision-first")).Code);
        await SetBalancesAsync(50, 60, 70);

        var second = await ProvisionAsync("test-provision-second");

        Assert.Equal("ALREADY_CLAIMED", second.Code);
        Assert.Null(second.View);
        await using var db = _db.CreateContext();
        Assert.Equal(1, await db.Estates.CountAsync());
        Assert.Equal(1, await db.Rooms.CountAsync());
        Assert.Equal(1, await db.EstateBuildSlots.CountAsync());
        Assert.Equal(1, await db.Squads.CountAsync());
        Assert.Equal(1, await db.CommandReceipts.CountAsync());
        Assert.False(await db.CommandReceipts.AnyAsync(r => r.CommandId == "test-provision-second"));
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((50, 60, 70), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task StartingGrant_PreservesEarnedBalances()
    {
        // CODEX review regression: provisioning must not erase previously earned currency.
        await AddPlayerAsync(OwnerId, OwnerUsername, platinum: 777, spirit: 5, donation: 3);

        var reply = await ProvisionAsync("test-provision-set");

        Assert.Equal("OK", reply.Code);
        await using var db = _db.CreateContext();
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((1777, 1005, 103), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task ConcurrentDifferentCommands_GrantExactlyOnce()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);

        await using var firstDb = _db.CreateContext();
        await using var secondDb = _db.CreateContext();
        var replies = await Task.WhenAll(
            EstateProvisioning.ProvisionAsync(firstDb, OwnerId, "test-provision-concurrent-a", _clock),
            EstateProvisioning.ProvisionAsync(secondDb, OwnerId, "test-provision-concurrent-b", _clock));

        var granted = Assert.Single(replies, r => r.Code == "OK");
        Assert.False(granted.Replayed);
        Assert.Single(replies, r => r.Code == "ALREADY_CLAIMED");

        await using var db = _db.CreateContext();
        Assert.Equal(1, await db.Estates.CountAsync());
        Assert.Equal(1, await db.Rooms.CountAsync());
        Assert.Equal(1, await db.EstateBuildSlots.CountAsync());
        Assert.Equal(1, await db.Squads.CountAsync());
        Assert.Equal(1, await db.CommandReceipts.CountAsync());
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((1000, 1000, 100), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task ConcurrentSameCommand_ReplaysForOneOfTwoProcesses()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);

        await using var firstDb = _db.CreateContext();
        await using var secondDb = _db.CreateContext();
        var replies = await Task.WhenAll(
            EstateProvisioning.ProvisionAsync(firstDb, OwnerId, "test-provision-same", _clock),
            EstateProvisioning.ProvisionAsync(secondDb, OwnerId, "test-provision-same", _clock));

        Assert.All(replies, r => Assert.Equal("OK", r.Code));
        Assert.Single(replies, r => !r.Replayed);
        Assert.Single(replies, r => r.Replayed);
        Assert.Equal(replies[0].View!.EstateId, replies[1].View!.EstateId);

        await using var db = _db.CreateContext();
        Assert.Equal(1, await db.Estates.CountAsync());
        Assert.Equal(1, await db.Squads.CountAsync());
        Assert.Equal(1, await db.CommandReceipts.CountAsync());
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((1000, 1000, 100), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task Failure_WhileWritingReceipt_RollsBackWholeGrant()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        await CreateFailureTriggerAsync();

        try
        {
            var reply = await ProvisionAsync("test-provision-rollback");
            Assert.Equal("INTERNAL", reply.Code);
        }
        finally
        {
            await DropFailureTriggerAsync();
        }

        await using var db = _db.CreateContext();
        Assert.Equal(0, await db.Estates.CountAsync());
        Assert.Equal(0, await db.Rooms.CountAsync());
        Assert.Equal(0, await db.EstateBuildSlots.CountAsync());
        Assert.Equal(0, await db.Squads.CountAsync());
        Assert.Equal(0, await db.CommandReceipts.CountAsync());
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((0, 0, 0), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task Ownership_IsIsolated_AndDeletingOwnerCascadesOnlyOwnRows()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        await AddPlayerAsync(OtherOwnerId, OtherUsername);

        var own = await ProvisionAsync("test-provision-own");
        var other = await ProvisionAsync("test-provision-other", OtherOwnerId);
        Assert.Equal("OK", own.Code);
        Assert.Equal("OK", other.Code);

        await using (var db = _db.CreateContext())
        {
            Assert.Single(await EstateOwnership.ListOwnedAsync(db, OwnerId));
            Assert.Single(await EstateOwnership.ListOwnedAsync(db, OtherOwnerId));
            Assert.Null(await EstateOwnership.FindOwnedAsync(db, OwnerId, other.View!.EstateId));
            Assert.Null(await EstateOwnership.FindOwnedRoomAsync(db, OwnerId, other.View!.KapishcheRoomId));
            Assert.Empty(await EstateOwnership.ListOwnedRoomsAsync(db, OwnerId, other.View!.EstateId));
            Assert.Single(await EstateOwnership.ListOwnedRoomsAsync(db, OwnerId, own.View!.EstateId));
            Assert.Single(await db.Squads.Where(s => s.PlayerId == OwnerId).ToListAsync());
            Assert.Single(await db.Squads.Where(s => s.PlayerId == OtherOwnerId).ToListAsync());
        }

        await using (var db = _db.CreateContext())
        {
            db.Players.Remove(await db.Players.SingleAsync(p => p.Id == OwnerId));
            await db.SaveChangesAsync();
        }

        await using (var db = _db.CreateContext())
        {
            Assert.False(await db.Estates.AnyAsync(e => e.OwnerId == OwnerId));
            Assert.False(await db.Rooms.AnyAsync(r => r.Id == own.View!.KapishcheRoomId));
            Assert.False(await db.EstateBuildSlots.AnyAsync(s => s.EstateId == own.View!.EstateId));
            Assert.False(await db.Squads.AnyAsync(s => s.PlayerId == OwnerId));
            Assert.False(await db.CommandReceipts.AnyAsync(r => r.OwnerId == OwnerId));

            Assert.True(await db.Estates.AnyAsync(e => e.OwnerId == OtherOwnerId));
            Assert.True(await db.Rooms.AnyAsync(r => r.Id == other.View!.KapishcheRoomId));
            Assert.True(await db.EstateBuildSlots.AnyAsync(s => s.EstateId == other.View!.EstateId));
            Assert.True(await db.Squads.AnyAsync(s => s.PlayerId == OtherOwnerId));
            Assert.True(await db.CommandReceipts.AnyAsync(r => r.OwnerId == OtherOwnerId));
        }
    }

    [PostgresFact]
    public async Task MissingPlayer_ReturnsNotFound_WithoutRows()
    {
        var reply = await ProvisionAsync("test-provision-missing", "test-player-missing");

        Assert.Equal("NOT_FOUND", reply.Code);
        await using var db = _db.CreateContext();
        Assert.Equal(0, await db.Estates.CountAsync());
        Assert.Equal(0, await db.CommandReceipts.CountAsync());
    }

    [PostgresFact]
    public async Task InvalidCommandId_IsRejectedBeforeAnyWrite()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);

        foreach (string? invalid in new string?[] { null, string.Empty, "   ", new string('x', 65) })
        {
            var reply = await ProvisionAsync(invalid!);
            Assert.Equal("INVALID_REQUEST", reply.Code);
        }

        var emptyOwner = await ProvisionAsync("test-provision-ownerless", owner: " ");
        Assert.Equal("INVALID_REQUEST", emptyOwner.Code);

        await using var db = _db.CreateContext();
        Assert.Equal(0, await db.Estates.CountAsync());
        Assert.Equal(0, await db.CommandReceipts.CountAsync());
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        Assert.Equal((0, 0, 0), (player.Platinum, player.SpiritEnergy, player.DonationCoins));
    }

    [PostgresFact]
    public async Task Controller_ReturnsFlatResponse_Replays_AndMapsSecondCommandTo409()
    {
        await AddPlayerAsync(OwnerId, OwnerUsername);
        await using var db = _db.CreateContext();
        var controller = CreateController(db);

        var ok = await controller.Provision(new ProvisionEstateRequest { CommandId = "test-api-1" });
        Assert.Equal(200, TestResponse.StatusCodeOf(ok));
        var json = TestResponse.JsonOf(ok);
        Assert.False(json.GetProperty("replayed").GetBoolean());
        Assert.Equal(1000, json.GetProperty("platinum").GetInt32());
        Assert.Equal(1000, json.GetProperty("spiritEnergy").GetInt32());
        Assert.Equal(100, json.GetProperty("donationCoins").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("estateId").GetString()));

        var replay = await controller.Provision(new ProvisionEstateRequest { CommandId = "test-api-1" });
        Assert.Equal(200, TestResponse.StatusCodeOf(replay));
        Assert.True(TestResponse.JsonOf(replay).GetProperty("replayed").GetBoolean());

        var second = await controller.Provision(new ProvisionEstateRequest { CommandId = "test-api-2" });
        Assert.Equal(409, TestResponse.StatusCodeOf(second));
        Assert.Equal("ALREADY_CLAIMED",
            TestResponse.JsonOf(second).GetProperty("code").GetString());
    }

    private async Task<EstateProvisioningReply> ProvisionAsync(string? commandId, string owner = OwnerId)
    {
        await using var db = _db.CreateContext();
        return await EstateProvisioning.ProvisionAsync(db, owner, commandId, _clock);
    }

    private async Task AddPlayerAsync(
        string id,
        string username,
        int platinum = 0,
        int spirit = 0,
        int donation = 0)
    {
        await using var db = _db.CreateContext();
        db.Players.Add(new Player
        {
            Id = id,
            Username = username,
            PasswordHash = "TEST-ONLY-NOT-A-HASH",
            ContinentId = 1,
            CityId = 1,
            CreatedAt = ClockNow,
            LastLogin = ClockNow,
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = platinum,
            SpiritEnergy = spirit,
            DonationCoins = donation,
            Language = "ru"
        });
        await db.SaveChangesAsync();
    }

    private async Task SetBalancesAsync(int platinum, int spirit, int donation)
    {
        await using var db = _db.CreateContext();
        var player = await db.Players.SingleAsync(p => p.Id == OwnerId);
        player.Platinum = platinum;
        player.SpiritEnergy = spirit;
        player.DonationCoins = donation;
        await db.SaveChangesAsync();
    }

    private async Task CreateFailureTriggerAsync()
    {
        await using var db = _db.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION estate_provision_fail() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'E02-03 test failure';
            END;
            $$ LANGUAGE plpgsql;
            DROP TRIGGER IF EXISTS estate_provision_fail ON "CommandReceipts";
            CREATE TRIGGER estate_provision_fail
                BEFORE INSERT ON "CommandReceipts"
                FOR EACH ROW EXECUTE FUNCTION estate_provision_fail();
            """);
    }

    private async Task DropFailureTriggerAsync()
    {
        await using var db = _db.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER IF EXISTS estate_provision_fail ON "CommandReceipts";
            DROP FUNCTION IF EXISTS estate_provision_fail();
            """);
    }

    private EstateController CreateController(AncientGameContext db, string? ownerId = OwnerId) =>
        new(db, _clock)
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = ownerId is null
                        ? new ClaimsPrincipal(new ClaimsIdentity())
                        : new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim("playerId", ownerId) }, "test"))
                }
            }
        };

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now;

        public Clock(DateTime utcNow) => _now = new DateTimeOffset(utcNow, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }
}
