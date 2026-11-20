using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AncientServer.Tests;

/// <summary>
/// E02-02: поместье, экземпляры комнат и общий строительный слот на изолированном
/// PostgreSQL (S12). Проверяется критерий карточки:
/// <list type="bullet">
/// <item>чтение только своих объектов: чужое поместье/комната неотличимы от отсутствующих;</item>
/// <item>FK на владельца и поместье, каскад при удалении игрока и поместья;</item>
/// <item>уникальность (EstateId, SlotId) и отсутствие глобального запрета на повтор типа;</item>
/// <item>один общий строительный слот на поместье;</item>
/// <item>уровень комнаты — факт, а не статус операции; состояние переживает новый DbContext.</item>
/// </list>
///
/// Данные синтетические (`test-*`), это не контент и не баланс.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class EstateModelTests : IAsyncLifetime
{
    private const string SecondPlayerId = "test-player-0004";
    private const string SecondPlayerUsername = "test_player_0004";

    private static readonly DateTime CreatedAtUtc = new(2026, 2, 2, 12, 0, 0, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public EstateModelTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task OwnObjects_AreVisible_AndForeignOnesLookMissing()
    {
        var own = await CreateEstateAsync(TestSeed.PlayerId);
        await AddSecondPlayerAsync();
        var foreign = await CreateEstateAsync(SecondPlayerId, "capital-b");

        await using var context = _db.CreateContext();

        var estate = await EstateOwnership.FindOwnedAsync(context, TestSeed.PlayerId, own.EstateId);
        Assert.NotNull(estate);
        Assert.Equal(TestSeed.PlayerId, estate!.OwnerId);
        Assert.Equal(new[] { "capital-1", "capital-2" }, estate.Rooms.Select(r => r.SlotId).OrderBy(s => s).ToArray());
        Assert.NotNull(estate.BuildSlot);

        // Чужое и несуществующее неразличимы: оба — null.
        Assert.Null(await EstateOwnership.FindOwnedAsync(context, SecondPlayerId, own.EstateId));
        Assert.Null(await EstateOwnership.FindOwnedAsync(context, TestSeed.PlayerId, "missing-estate"));
        Assert.Null(await EstateOwnership.FindOwnedRoomAsync(context, SecondPlayerId, own.KapishcheRoomId));
        Assert.Null(await EstateOwnership.FindOwnedRoomAsync(context, TestSeed.PlayerId, foreign.KapishcheRoomId));

        // Чужое поместье по известному ID не отдаёт и комнат.
        Assert.Empty(await EstateOwnership.ListOwnedRoomsAsync(context, TestSeed.PlayerId, foreign.EstateId));
        Assert.Equal(2, (await EstateOwnership.ListOwnedRoomsAsync(context, TestSeed.PlayerId, own.EstateId)).Count);

        // Списки фильтруются по владельцу; пустой владелец не открывает ничего.
        var ownList = await EstateOwnership.ListOwnedAsync(context, TestSeed.PlayerId);
        Assert.Single(ownList);
        Assert.Equal(own.EstateId, ownList[0].Id);
        Assert.Equal(foreign.EstateId, Assert.Single(await EstateOwnership.ListOwnedAsync(context, SecondPlayerId)).Id);
        Assert.Empty(await EstateOwnership.OwnedBy(context, null).ToListAsync());
        Assert.Empty(await EstateOwnership.OwnedBy(context, " ").ToListAsync());
        Assert.Empty(await EstateOwnership.OwnedRooms(context, null).ToListAsync());
        Assert.Null(await EstateOwnership.FindOwnedAsync(context, TestSeed.PlayerId, " "));
        Assert.Null(await EstateOwnership.FindOwnedRoomAsync(context, TestSeed.PlayerId, null));
    }

    [PostgresFact]
    public async Task SlotIsUniquePerEstate_ButRoomKindMayRepeat()
    {
        await AddSecondPlayerAsync();
        var first = await CreateEstateAsync(TestSeed.PlayerId);
        var second = await CreateEstateAsync(SecondPlayerId, "capital-b");

        // Тот же (EstateId, SlotId) — отказ БД, даже если тип комнаты другой.
        await using (var context = _db.CreateContext())
        {
            context.Rooms.Add(new Room
            {
                EstateId = first.EstateId,
                SlotId = "capital-1",
                Kind = "gospital",
                Level = 1,
                CreatedAtUtc = CreatedAtUtc
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, SqlStateOf(error));
        }

        // Тот же тип в другом слоте и в другом поместье допустим: (EstateId, Kind) не уникален.
        await using (var context = _db.CreateContext())
        {
            context.Rooms.AddRange(
                new Room
                {
                    EstateId = first.EstateId,
                    SlotId = "capital-9",
                    Kind = "kapishche",
                    Level = 1,
                    CreatedAtUtc = CreatedAtUtc
                },
                new Room
                {
                    EstateId = second.EstateId,
                    SlotId = "capital-1",
                    Kind = "khranilishche",
                    Level = 1,
                    CreatedAtUtc = CreatedAtUtc
                });
            await context.SaveChangesAsync();
        }

        Assert.Equal(2, await _db.CountAsync(
            $"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{first.EstateId}' AND \"Kind\" = 'kapishche'"));
    }

    [PostgresFact]
    public async Task DatabaseRejectsUnknownOwnerEstateAndRoomReferences()
    {
        var estate = await CreateEstateAsync(TestSeed.PlayerId);

        await using (var context = _db.CreateContext())
        {
            context.Estates.Add(new Estate { OwnerId = "missing-player", CreatedAtUtc = CreatedAtUtc });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, SqlStateOf(error));
        }

        await using (var context = _db.CreateContext())
        {
            context.Rooms.Add(new Room
            {
                EstateId = "missing-estate",
                SlotId = "capital-3",
                Kind = "gospital",
                Level = 1,
                CreatedAtUtc = CreatedAtUtc
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, SqlStateOf(error));
        }

        await using (var context = _db.CreateContext())
        {
            context.EstateBuildSlots.Add(new EstateBuildSlot
            {
                EstateId = "missing-estate",
                CreatedAtUtc = CreatedAtUtc
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, SqlStateOf(error));
        }

        Assert.Equal(2, await _db.CountAsync(
            $"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{estate.EstateId}'"));
    }

    [PostgresFact]
    public async Task BuildSlot_IsSinglePerEstate_AndRejectsSecondRow()
    {
        await AddSecondPlayerAsync();
        var first = await CreateEstateAsync(TestSeed.PlayerId);
        await CreateEstateAsync(SecondPlayerId, "capital-b");

        // При создании каждого поместья слот один: всего две строки на два поместья.
        Assert.Equal(2, await _db.CountAsync("SELECT count(*) FROM \"EstateBuildSlots\""));

        await using (var context = _db.CreateContext())
        {
            context.EstateBuildSlots.Add(new EstateBuildSlot
            {
                EstateId = first.EstateId,
                CreatedAtUtc = CreatedAtUtc
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, SqlStateOf(error));
        }

        Assert.Equal(1, await _db.CountAsync(
            $"SELECT count(*) FROM \"EstateBuildSlots\" WHERE \"EstateId\" = '{first.EstateId}'"));
    }

    [PostgresFact]
    public async Task DeletingPlayer_CascadesOwnEstateRoomsAndSlot_WithoutTouchingOthers()
    {
        await AddSecondPlayerAsync();
        var own = await CreateEstateAsync(TestSeed.PlayerId);
        var other = await CreateEstateAsync(SecondPlayerId, "capital-b");

        await using (var context = _db.CreateContext())
        {
            context.Players.Remove(await context.Players.SingleAsync(p => p.Id == SecondPlayerId));
            await context.SaveChangesAsync();
        }

        // Поместье оставшегося игрока цело.
        Assert.Equal(1, await _db.CountAsync($"SELECT count(*) FROM \"Estates\" WHERE \"Id\" = '{own.EstateId}'"));
        Assert.Equal(2, await _db.CountAsync($"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{own.EstateId}'"));
        Assert.Equal(1, await _db.CountAsync($"SELECT count(*) FROM \"EstateBuildSlots\" WHERE \"EstateId\" = '{own.EstateId}'"));

        // У удалённого игрока не осталось ни поместья, ни комнат, ни слота.
        Assert.Equal(0, await _db.CountAsync($"SELECT count(*) FROM \"Estates\" WHERE \"Id\" = '{other.EstateId}'"));
        Assert.Equal(0, await _db.CountAsync($"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{other.EstateId}'"));
        Assert.Equal(0, await _db.CountAsync($"SELECT count(*) FROM \"EstateBuildSlots\" WHERE \"EstateId\" = '{other.EstateId}'"));
    }

    [PostgresFact]
    public async Task DeletingEstate_CascadesRoomsAndBuildSlot()
    {
        var estate = await CreateEstateAsync(TestSeed.PlayerId);

        await using (var context = _db.CreateContext())
        {
            context.Estates.Remove(await context.Estates.SingleAsync(e => e.Id == estate.EstateId));
            await context.SaveChangesAsync();
        }

        Assert.Equal(0, await _db.CountAsync($"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{estate.EstateId}'"));
        Assert.Equal(0, await _db.CountAsync($"SELECT count(*) FROM \"EstateBuildSlots\" WHERE \"EstateId\" = '{estate.EstateId}'"));
    }

    [PostgresFact]
    public async Task LevelAndSlot_SurviveNewDbContext_AndLevelIsNotOperationStatus()
    {
        var created = await CreateEstateAsync(TestSeed.PlayerId);

        // Меняем уровень комнаты отдельным контекстом: это факт комнаты, а не операция.
        await using (var context = _db.CreateContext())
        {
            var room = await EstateOwnership.FindOwnedRoomAsync(context, TestSeed.PlayerId, created.KapishcheRoomId);
            Assert.NotNull(room);
            room!.Level = 7;
            await context.SaveChangesAsync();
        }

        await using (var context = _db.CreateContext())
        {
            var estate = await EstateOwnership.FindOwnedAsync(context, TestSeed.PlayerId, created.EstateId);
            Assert.NotNull(estate);
            Assert.Equal(TestSeed.PlayerId, estate!.OwnerId);
            Assert.Equal(CreatedAtUtc, estate.CreatedAtUtc);
            Assert.NotNull(estate.BuildSlot);

            var kapishche = Assert.Single(estate.Rooms, r => r.SlotId == "capital-1");
            Assert.Equal("kapishche", kapishche.Kind);
            Assert.Equal(7, kapishche.Level);

            // Уровень — не статус операции: ready/claimed/эффект живут в Operations (E03/E04, U1).
            var roomType = context.Model.FindEntityType(typeof(Room));
            Assert.NotNull(roomType);
            var propertyNames = roomType!.GetProperties().Select(p => p.Name).ToArray();
            Assert.DoesNotContain("Status", propertyNames);
            Assert.DoesNotContain("ReadyAtUtc", propertyNames);
            Assert.DoesNotContain("ClaimedAtUtc", propertyNames);
            Assert.DoesNotContain("EffectAppliedAtUtc", propertyNames);

            // Модель уникальна по (EstateId, SlotId) и не уникальна по (EstateId, Kind).
            var uniqueIndexes = roomType.GetIndexes().Where(i => i.IsUnique).ToArray();
            Assert.Contains(uniqueIndexes, i =>
                i.Properties.Select(p => p.Name).SequenceEqual(new[] { "EstateId", "SlotId" }));
            Assert.DoesNotContain(uniqueIndexes, i =>
                i.Properties.Select(p => p.Name).SequenceEqual(new[] { "EstateId", "Kind" }));
        }
    }

    [PostgresFact]
    public async Task DatabaseRejectsOutOfRangeLevelAndEmptySlotOrKind()
    {
        var estate = await CreateEstateAsync(TestSeed.PlayerId);

        // 1…35 — уровни книги (BUILDING-DATA-SPEC.md §2); пустые значения не «исправляются».
        await AssertRejectedAsync(0, "capital-10", "gospital");
        await AssertRejectedAsync(36, "capital-11", "gospital");
        await AssertRejectedAsync(1, string.Empty, "gospital");
        await AssertRejectedAsync(1, "capital-12", string.Empty);

        Assert.Equal(2, await _db.CountAsync(
            $"SELECT count(*) FROM \"Rooms\" WHERE \"EstateId\" = '{estate.EstateId}'"));

        async Task AssertRejectedAsync(int level, string slotId, string kind)
        {
            await using var context = _db.CreateContext();
            context.Rooms.Add(new Room
            {
                EstateId = estate.EstateId,
                SlotId = slotId,
                Kind = kind,
                Level = level,
                CreatedAtUtc = CreatedAtUtc
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, SqlStateOf(error));
        }
    }

    private async Task AddSecondPlayerAsync()
    {
        await using var context = _db.CreateContext();
        context.Players.Add(new Player
        {
            Id = SecondPlayerId,
            Username = SecondPlayerUsername,
            PasswordHash = "TEST-ONLY-NOT-A-HASH",
            ContinentId = 1,
            CityId = 1,
            CreatedAt = CreatedAtUtc,
            LastLogin = CreatedAtUtc,
            IsActive = true,
            Level = 1,
            Platinum = 0,
            SpiritEnergy = 0,
            Language = "ru"
        });
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Синтетическое поместье с Капищем 1 и Хранилищем 1 плюс единственный слот.
    /// Слот создаётся здесь же: E02-03 обязана делать то же при выдаче поместья.
    /// </summary>
    private async Task<(string EstateId, string KapishcheRoomId, string StorageRoomId)> CreateEstateAsync(
        string ownerId,
        string slotPrefix = "capital")
    {
        var estateId = Guid.NewGuid().ToString("N");
        var kapishcheRoomId = Guid.NewGuid().ToString("N");
        var storageRoomId = Guid.NewGuid().ToString("N");

        await using (var context = _db.CreateContext())
        {
            context.Estates.Add(new Estate
            {
                Id = estateId,
                OwnerId = ownerId,
                CreatedAtUtc = CreatedAtUtc
            });
            await context.SaveChangesAsync();
        }

        await using (var context = _db.CreateContext())
        {
            context.Rooms.AddRange(
                new Room
                {
                    Id = kapishcheRoomId,
                    EstateId = estateId,
                    SlotId = $"{slotPrefix}-1",
                    Kind = "kapishche",
                    Level = 1,
                    CreatedAtUtc = CreatedAtUtc
                },
                new Room
                {
                    Id = storageRoomId,
                    EstateId = estateId,
                    SlotId = $"{slotPrefix}-2",
                    Kind = "khranilishche",
                    Level = 1,
                    CreatedAtUtc = CreatedAtUtc
                });
            context.EstateBuildSlots.Add(new EstateBuildSlot
            {
                EstateId = estateId,
                CreatedAtUtc = CreatedAtUtc
            });
            await context.SaveChangesAsync();
        }

        return (estateId, kapishcheRoomId, storageRoomId);
    }

    private static string? SqlStateOf(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState;
            }
        }

        return null;
    }
}
