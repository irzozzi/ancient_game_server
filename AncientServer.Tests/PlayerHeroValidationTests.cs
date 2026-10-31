using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// H02: правила создания экземпляра героя до записи в БД.
///
/// Проверяется то, что в HERO-OWNERSHIP.md названо обязательным:
/// ID и владелец назначаются сервером (§4 R-3, I-1), уровень при создании — 1 (§6 D-2),
/// недопустимые значения отклоняются, а не «исправляются» (§10 E7), ID шаблона — в форме
/// `heroes.hero.&lt;slug&gt;` (CONTENT-SCHEMA.md §4.1).
///
/// Базы нет: контекст смотрит на закрытый порт (TestDb), запросы в этих тестах не выполняются.
/// </summary>
public class PlayerHeroValidationTests
{
    private static readonly DateTime IssuedAtUtc = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private const string ValidTemplateId = "heroes.hero.test-hero";
    private const int ValidTemplateVersion = 7;

    [Theory]
    [InlineData("heroes.hero.medvedko")]
    [InlineData("heroes.hero.test-hero")]
    [InlineData("heroes.hero.hero-001")]
    [InlineData("heroes.hero.a1")]
    public void TemplateId_AcceptsStableContentIdForm(string templateId)
    {
        Assert.True(PlayerHero.IsValidTemplateId(templateId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("heroes.hero.")]
    [InlineData("Воитель")]
    [InlineData("heroes.hero.Медведко")]
    [InlineData("heroes.hero.Medvedko")]
    [InlineData("heroes.hero.medvedko_copy")]
    [InlineData("heroes.mob.medvedko")]
    [InlineData("cities.city.matoria-1")]
    [InlineData("skills.skill.medvedko-passive-1")]
    [InlineData(" heroes.hero.medvedko")]
    public void TemplateId_RejectsAnythingElse(string? templateId)
    {
        Assert.False(PlayerHero.IsValidTemplateId(templateId));
    }

    [Fact]
    public void TemplateId_LongerThanColumn_IsRejected()
    {
        // Колонка TemplateId — 80 символов (CONTENT-SCHEMA.md §4.1), а не «сколько влезет».
        var tooLong = "heroes.hero." + new string('a', PlayerHero.TemplateIdMaxLength);
        Assert.True(tooLong.Length > PlayerHero.TemplateIdMaxLength);
        Assert.False(PlayerHero.IsValidTemplateId(tooLong));
    }

    [Fact]
    public void Create_AssignsOwnerServerIdAndStartingLevel()
    {
        using var context = TestDb.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context,
            playerId: TestSeed.PlayerId,
            templateId: ValidTemplateId,
            templateVersion: ValidTemplateVersion,
            stars: 4,
            nowUtc: IssuedAtUtc);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Errors);

        var hero = Assert.IsType<PlayerHero>(result.Hero);
        Assert.Equal(TestSeed.PlayerId, hero.PlayerId);
        Assert.Equal(ValidTemplateId, hero.TemplateId);
        Assert.Equal(ValidTemplateVersion, hero.TemplateVersion);
        Assert.Equal(1, hero.Level);                       // D-2
        Assert.Equal(4, hero.Stars);                       // стартовые звёзды золотого, S4 G3:H6
        Assert.Equal(IssuedAtUtc, hero.CreatedAtUtc);

        // I-1: ID экземпляра — 32 hex и никогда не равен ID шаблона.
        Assert.Equal(32, hero.Id.Length);
        Assert.True(hero.Id.All(char.IsAsciiHexDigit));
        Assert.NotEqual(hero.Id, hero.TemplateId);

        Assert.Equal(EntityState.Added, context.Entry(hero).State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(13)]
    [InlineData(250)]
    public void Create_RejectsStarsOutsideScale(int stars)
    {
        using var context = TestDb.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, TestSeed.PlayerId, ValidTemplateId, ValidTemplateVersion, stars, IssuedAtUtc);

        Assert.False(result.Succeeded);
        Assert.Null(result.Hero);
        Assert.Equal(new[] { PlayerHeroErrorCodes.StarsInvalid }, result.Errors);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public void Create_RejectsTemplateVersionBelowOne(int templateVersion)
    {
        using var context = TestDb.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, TestSeed.PlayerId, ValidTemplateId, templateVersion, 2, IssuedAtUtc);

        Assert.False(result.Succeeded);
        Assert.Null(result.Hero);
        Assert.Equal(new[] { PlayerHeroErrorCodes.TemplateVersionInvalid }, result.Errors);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsMissingOwner(string? playerId)
    {
        using var context = TestDb.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, playerId, ValidTemplateId, ValidTemplateVersion, 2, IssuedAtUtc);

        Assert.False(result.Succeeded);
        Assert.Null(result.Hero);
        Assert.Equal(new[] { PlayerHeroErrorCodes.OwnerRequired }, result.Errors);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public void Create_RejectsInvalidInput_AndReportsAllProblems()
    {
        using var context = TestDb.CreateContext();

        var result = PlayerHeroOwnership.Create(
            context, playerId: " ", templateId: "Воитель", templateVersion: 0, stars: 13, nowUtc: IssuedAtUtc);

        Assert.False(result.Succeeded);
        Assert.Null(result.Hero);
        Assert.Equal(
            new[]
            {
                PlayerHeroErrorCodes.OwnerRequired,
                PlayerHeroErrorCodes.TemplateIdInvalid,
                PlayerHeroErrorCodes.TemplateVersionInvalid,
                PlayerHeroErrorCodes.StarsInvalid
            },
            result.Errors);

        // Ничего не добавлено в контекст и ничего не «исправлено» значениями по умолчанию (E7).
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public void LevelLimits_AreTheStatsRange_NotTheCostTableRange()
    {
        // Предел статов книги — 250 (HERO-OWNERSHIP §6.1). Таблица стоимости уровня
        // заканчивается на 220, но это не предел героя (Q2), и модель его не занижает.
        Assert.Equal(250, PlayerHero.MaxLevel);
        Assert.Equal(1, PlayerHero.MinLevel);
        Assert.Equal(1, PlayerHero.MinStars);
        Assert.Equal(12, PlayerHero.MaxStars);
    }
}
