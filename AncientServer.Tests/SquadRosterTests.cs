using System.Security.Claims;
using AncientServer.Controllers;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class SquadRosterTests : IAsyncLifetime
{
    private readonly PostgresFixture _db;
    public SquadRosterTests(PostgresFixture db) => _db = db;
    public async Task InitializeAsync()
    {
        await _db.ResetAsync();
        await using var db = _db.CreateContext();
        db.Players.Add(new Player { Id = "other", Username = "other", CreatedAt = DateTime.UtcNow, LastLogin = DateTime.UtcNow });
        db.Squads.AddRange(new Squad { Id = "s1", PlayerId = TestSeed.PlayerId },
            new Squad { Id = "s2", PlayerId = TestSeed.PlayerId }, new Squad { Id = "foreign", PlayerId = "other" });
        for (int i = 1; i <= 6; i++) db.PlayerHeroes.Add(new PlayerHero {
            Id = "h" + i, PlayerId = TestSeed.PlayerId, TemplateId = "heroes.hero.test-" + i,
            TemplateVersion = 1, Stars = 1, CreatedAtUtc = DateTime.UtcNow });
        db.PlayerHeroes.Add(new PlayerHero { Id = "foreign-hero", PlayerId = "other",
            TemplateId = "heroes.hero.test-1", TemplateVersion = 1, Stars = 1, CreatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }
    public Task DisposeAsync() => _db.ResetAsync();
    private async Task<RosterStatus> Set(string squad, int position, string? hero)
    {
        await using var db = _db.CreateContext();
        return await SquadRoster.SetAsync(db, TestSeed.PlayerId, squad, position, hero);
    }

    [PostgresFact]
    public async Task FiveSlots_AndReplacementAndDeletion_AreIdempotent()
    {
        for (int i = 1; i <= 5; i++) Assert.Equal(RosterStatus.Success, await Set("s1", i, "h" + i));
        Assert.Equal(RosterStatus.InvalidPosition, await Set("s1", 6, "h6"));
        Assert.Equal(RosterStatus.Success, await Set("s1", 1, "h6"));
        Assert.Equal(RosterStatus.Success, await Set("s1", 1, "h6"));
        Assert.Equal(RosterStatus.Success, await Set("s1", 1, null));
        Assert.Equal(RosterStatus.Success, await Set("s1", 1, null));
        await using var db = _db.CreateContext();
        Assert.Equal(4, await db.SquadMembers.CountAsync());
        Assert.False(await db.SquadMembers.AnyAsync(m => m.PlayerHeroId == "h1" || m.PlayerHeroId == "h6"));
    }
    [PostgresFact]
    public async Task SameHero_CannotOccupyTwoSlotsOrTwoSquads()
    {
        Assert.Equal(RosterStatus.Success, await Set("s1", 1, "h1"));
        Assert.Equal(RosterStatus.HeroAlreadyAssigned, await Set("s1", 2, "h1"));
        Assert.Equal(RosterStatus.HeroAlreadyAssigned, await Set("s2", 1, "h1"));
    }
    [PostgresFact]
    public async Task ForeignSquadAndHero_AreIndistinguishableFromMissing()
    {
        Assert.Equal(RosterStatus.NotFound, await Set("foreign", 1, "h1"));
        Assert.Equal(RosterStatus.NotFound, await Set("missing", 1, "h1"));
        Assert.Equal(RosterStatus.HeroNotFound, await Set("s1", 1, "foreign-hero"));
        Assert.Equal(RosterStatus.HeroNotFound, await Set("s1", 1, "missing"));
    }
    [PostgresFact]
    public async Task ConcurrentAssignments_OnlyOneSquadGetsHero()
    {
        var results = await Task.WhenAll(Set("s1", 1, "h1"), Set("s2", 1, "h1"));
        Assert.Single(results, s => s == RosterStatus.Success);
        Assert.Single(results, s => s == RosterStatus.HeroAlreadyAssigned);
    }
    [PostgresFact]
    public async Task Database_RejectsCrossOwnerMembership_AndSixthSlot()
    {
        await using (var db = _db.CreateContext())
        {
            db.SquadMembers.Add(new SquadMember { SquadId = "foreign", PlayerId = TestSeed.PlayerId, PlayerHeroId = "h1", Position = 1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = _db.CreateContext())
        {
            db.SquadMembers.Add(new SquadMember { SquadId = "s1", PlayerId = TestSeed.PlayerId, PlayerHeroId = "h1", Position = 6 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
    [PostgresFact]
    public async Task ApiListsOnlyOwnSquads_AndRejectsMissingClaim()
    {
        await using var db = _db.CreateContext();
        var controller = new SquadsController(db) { ControllerContext = new ControllerContext {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim("playerId", TestSeed.PlayerId) }, "test")) } } };
        var json = TestResponse.JsonOf(await controller.GetMySquads());
        Assert.Equal(2, json.GetProperty("squads").GetArrayLength());
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.IsType<UnauthorizedResult>(await controller.SetMember("s1", 1, new SetSquadMemberRequest { HeroId = "h1" }));
        Assert.IsType<UnauthorizedResult>(await controller.RemoveMember("s1", 1));
        Assert.IsType<UnauthorizedResult>(await controller.GetMySquads());
        Assert.NotEmpty(typeof(SquadsController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
    }
    [PostgresFact]
    public async Task DeletingOwner_CascadesRosterAndHeroes_WithoutAffectingOtherPlayer()
    {
        await Set("s1", 1, "h1");
        await using var db = _db.CreateContext();
        db.Players.Remove(await db.Players.SingleAsync(p => p.Id == TestSeed.PlayerId));
        await db.SaveChangesAsync();
        Assert.Empty(await db.SquadMembers.ToListAsync());
        Assert.Single(await db.Squads.ToListAsync());
        Assert.Single(await db.PlayerHeroes.ToListAsync());
    }
}
