using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// H02: владение экземплярами героев на изолированном PostgreSQL (S12).
///
/// Что доказывается (критерий H02):
/// <list type="bullet">
/// <item>чужие экземпляры недоступны: выборки по владельцу не возвращают героев другого игрока,
/// чужой ID неотличим от несуществующего (HERO-OWNERSHIP §5 O-3, §10 E6);</item>
/// <item>связь с версией шаблона сохраняется: TemplateId и TemplateVersion записываются и читаются,
/// версия меньше 1 отвергается и кодом, и ограничением БД (CONTENT-SCHEMA.md §5.2);</item>
/// <item>удаление игрока удаляет только его героев (O-6), чужие остаются;</item>
/// <item>диапазоны уровня и звёзд держит сама таблица, а не только код (C-3).</item>
/// </list>
///
/// Данные синтетические (`test-*`), это не контент и не баланс.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class PlayerHeroOwnershipTests : IAsyncLifetime
{
    private const string SecondPlayerId = "test-player-0003";
    private const string SecondPlayerUsername = "test_player_0003";
    private const string TemplateId = "heroes.hero.test-hero";
    private const int TemplateVersion = 3;

    private static readonly DateTime IssuedAtUtc = new(2026, 2, 1, 8, 30, 0, DateTimeKind.Utc);

    private readonly PostgresFixture _db;

    public PlayerHeroOwnershipTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task ForeignHero_IsNotVisible_ForAnotherPlayer()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 2);
        await AddSecondPlayerAsync();

        await using (var context = _db.CreateContext())
        {
            // Владелец видит свой экземпляр.
            var own = await PlayerHeroOwnership.FindOwnedAsync(context, TestSeed.PlayerId, heroId);
            Assert.NotNull(own);
            Assert.Equal(TestSeed.PlayerId, own!.PlayerId);
            Assert.Single(await PlayerHeroOwnership.ListOwnedAsync(context, TestSeed.PlayerId));
        }

        await using (var context = _db.CreateContext())
        {
            // Другой игрок не получает экземпляр ни по ID, ни списком.
            Assert.Null(await PlayerHeroOwnership.FindOwnedAsync(context, SecondPlayerId, heroId));
            Assert.Empty(await PlayerHeroOwnership.ListOwnedAsync(context, SecondPlayerId));

            // Несуществующий ID и чужой ID ведут себя одинаково — 404 в H03, без раскрытия (E6).
            Assert.Null(await PlayerHeroOwnership.FindOwnedAsync(
                context, TestSeed.PlayerId, "ffffffffffffffffffffffffffffffff"));
        }
    }

    [PostgresFact]
    public async Task MissingOrEmptyOwnerClaim_ReturnsNoHeroes()
    {
        await CreateHeroAsync(TestSeed.PlayerId, stars: 1);

        await using var context = _db.CreateContext();

        // Пустой claim не должен превращаться в «все герои всех игроков» (O-2, O-3).
        Assert.Empty(await PlayerHeroOwnership.ListOwnedAsync(context, null));
        Assert.Empty(await PlayerHeroOwnership.ListOwnedAsync(context, string.Empty));
        Assert.Empty(await PlayerHeroOwnership.ListOwnedAsync(context, "   "));
    }

    [PostgresFact]
    public async Task Hero_KeepsTemplateIdAndVersion_Link()
    {
        var heroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 4);

        await using var context = _db.CreateContext();
        var hero = await context.PlayerHeroes.SingleAsync(h => h.Id == heroId);

        // I-2: версия набора контента на момент выдачи хранится вместе с экземпляром.
        Assert.Equal(TemplateId, hero.TemplateId);
        Assert.Equal(TemplateVersion, hero.TemplateVersion);

        // I-1 и I-3: ID экземпляра — 32 hex, не равен ID шаблона; полей шаблона в строке нет.
        Assert.Equal(32, hero.Id.Length);
        Assert.NotEqual(hero.TemplateId, hero.Id);
        Assert.Equal(IssuedAtUtc, hero.CreatedAtUtc);

        // Колонок имени/класса/редкости в таблице экземпляра быть не должно.
        var templateColumns = await _db.CountAsync("""
            SELECT count(*) FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'PlayerHeroes'
              AND column_name IN ('Name', 'NameRu', 'Rarity', 'Class')
            """);
        Assert.Equal(0, templateColumns);
    }

    [PostgresFact]
    public async Task DuplicateTemplate_IsRejected_AcrossContentVersions()
    {
        await CreateHeroAsync(TestSeed.PlayerId, stars: 2);
        await using var context = _db.CreateContext();
        var first = await context.PlayerHeroes.AsNoTracking().SingleAsync();
        first.Id = Guid.NewGuid().ToString("N");
        first.TemplateVersion++;
        context.PlayerHeroes.Add(first);
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task DeletingPlayer_RemovesOnlyHisHeroes()
    {
        var ownHeroId = await CreateHeroAsync(TestSeed.PlayerId, stars: 3);
        await AddSecondPlayerAsync();
        var foreignHeroId = await CreateHeroAsync(SecondPlayerId, stars: 3);

        await using (var context = _db.CreateContext())
        {
            var player = await context.Players.SingleAsync(p => p.Id == TestSeed.PlayerId);
            context.Players.Remove(player);
            await context.SaveChangesAsync();
        }

        await using (var context = _db.CreateContext())
        {
            // O-6: каскад сработал для героев удалённого игрока...
            Assert.False(await context.PlayerHeroes.AnyAsync(h => h.Id == ownHeroId));

            // ...и не затронул героев другого игрока.
            Assert.True(await context.PlayerHeroes.AnyAsync(h => h.Id == foreignHeroId));
            Assert.Equal(1, await context.PlayerHeroes.CountAsync());
        }

        // Старые данные других игроков на месте: город, континент, промокод из тестового набора.
        Assert.Equal(1, await _db.CountAsync("SELECT count(*) FROM \"Cities\""));
        Assert.Equal(1, await _db.CountAsync("SELECT count(*) FROM \"Continents\""));
        Assert.Equal(1, await _db.CountAsync("SELECT count(*) FROM \"PromoCodes\""));
    }

    [PostgresFact]
    public async Task Database_RejectsStarsOutsideScale()
    {
        // Теорию нельзя пометить Skipped без тестовой БД, поэтому значения проверяются в одном тесте:
        // каждое — в своём контексте, чтобы одна ошибка не «отравила» следующий случай.
        foreach (var stars in new[] { 0, 13 })
        {
            await using var context = _db.CreateContext();
            context.PlayerHeroes.Add(NewHero(TestSeed.PlayerId, stars: stars, level: 1, templateVersion: 1));

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }
    }

    [PostgresFact]
    public async Task Database_RejectsLevelOutsideStatsRange()
    {
        foreach (var level in new[] { 0, 251 })
        {
            await using var context = _db.CreateContext();
            context.PlayerHeroes.Add(NewHero(TestSeed.PlayerId, stars: 1, level: level, templateVersion: 1));

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }
    }

    [PostgresFact]
    public async Task Database_RejectsTemplateVersionBelowOne()
    {
        await using var context = _db.CreateContext();
        context.PlayerHeroes.Add(NewHero(TestSeed.PlayerId, stars: 1, level: 1, templateVersion: 0));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task Database_RejectsHeroWithoutExistingPlayer()
    {
        await using var context = _db.CreateContext();
        context.PlayerHeroes.Add(NewHero("test-player-missing", stars: 1, level: 1, templateVersion: 1));

        // FK на Players: экземпляр без владельца в БД не появится (O-1).
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private async Task<string> CreateHeroAsync(string playerId, int stars)
    {
        await using var context = _db.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, playerId, TemplateId, TemplateVersion, stars, IssuedAtUtc);

        Assert.True(result.Succeeded);
        await context.SaveChangesAsync();

        return result.Hero!.Id;
    }

    private static PlayerHero NewHero(string playerId, int stars, int level, int templateVersion) =>
        new()
        {
            Id = PlayerHeroOwnership.NewId(),
            PlayerId = playerId,
            TemplateId = TemplateId,
            TemplateVersion = templateVersion,
            Level = level,
            Stars = stars,
            CreatedAtUtc = IssuedAtUtc
        };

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
            CreatedAt = IssuedAtUtc.AddDays(-1),
            LastLogin = IssuedAtUtc.AddDays(-1),
            IsActive = true,
            Level = 1,
            Experience = 0,
            Platinum = 0,
            SpiritEnergy = 0,
            Language = "ru"
        });

        await context.SaveChangesAsync();
    }
}
