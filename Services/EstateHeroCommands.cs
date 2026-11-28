using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

// CODEX completion: provisional acquisition/star rules; player lock and command receipts
// are supplied by EstateCommands. Never accepts a client-selected owner or free balance.
internal static partial class EstateCommands
{
    private static async Task<object> BuyBadgeAsync(AncientGameContext db, Player player, string value, CancellationToken ct)
    {
        Require(int.TryParse(value, out var amount) && amount is >= 1 and <= 100, "INVALID_REQUEST");
        int cost = checked(amount * CompletionBalance.Data.BadgePlatinum); // Provisional source until team supplies badge rewards.
        Require(player.Platinum >= cost, "INSUFFICIENT_RESOURCES");
        var wallet = await db.PlayerHeroLevelResources.SingleOrDefaultAsync(x => x.PlayerId == player.Id, ct);
        if (wallet is null) { wallet = new() { PlayerId = player.Id }; db.Add(wallet); }
        wallet.Badges = checked(wallet.Badges + amount); player.Platinum -= cost;
        return new { badges = amount, platinum = cost, provisional = CompletionBalance.Data.Version };
    }
    private static async Task<object> HeroCommandAsync(AncientGameContext db, Player player,
        string action, EstateCommand request, DateTime now, CancellationToken ct)
    {
        Require(!await db.Set<Battle>().AnyAsync(x => x.PlayerId == player.Id && x.Active, ct), "BATTLE_ACTIVE");
        Require(!await MarchJourney.BusyAsync(db, player.Id, ct), "MARCH_ACTIVE");
        Require(!await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == player.Id, ct), "BATTLE_ACTIVE");
        if (action == "hero-starter")
        {
            Require(!await db.CommandReceipts.AnyAsync(x => x.OwnerId == player.Id &&
                x.Scope == "hero.starter.v1", ct), "ALREADY_CLAIMED");
            var templates = HeroContent.Templates.Where(x => x.Rarity == 1)
                .OrderBy(x => x.Id, StringComparer.Ordinal).Take(5).ToArray();
            Require(templates.Length == 5, "CONTENT_UNAVAILABLE");
            var granted = new List<string>();
            foreach (var template in templates)
            {
                // Existing characters are retained; duplicates become upgrade fragments.
                var hero = await db.PlayerHeroes.SingleOrDefaultAsync(x => x.PlayerId == player.Id &&
                    x.TemplateId == template.Id, ct);
                if (hero is null)
                {
                    hero = PlayerHeroOwnership.Create(db, player.Id, template.Id, template.Version, 1, now).Hero!;
                    Require(hero is not null, "CONTENT_UNAVAILABLE");
                }
                else
                {
                    var fragments = await db.PlayerHeroFragments.SingleOrDefaultAsync(x => x.HeroId == hero.Id, ct);
                    if (fragments is null) db.PlayerHeroFragments.Add(new() { HeroId = hero.Id, Amount = CompletionBalance.Data.DuplicateFragments });
                    else fragments.Amount = checked(fragments.Amount + CompletionBalance.Data.DuplicateFragments);
                }
                granted.Add(hero!.Id);
            }
            db.CommandReceipts.Add(new() { OwnerId = player.Id, Scope = "hero.starter.v1",
                CommandId = "once", Fingerprint = new string('0', 64), ResponseJson = Serialize(granted), CreatedAtUtc = now });
            return new { heroIds = granted, provisional = "hero-acquisition.v1" };
        }
        if (action == "hero-summon")
        {
            Require(request.TargetId == "" && request.Value == "", "INVALID_REQUEST");
            Require(player.Platinum >= CompletionBalance.Data.SummonPlatinum, "INSUFFICIENT_RESOURCES");
            bool secondSeason = await db.Continents.AnyAsync(x => x.IsCentral && x.IsAvailable, ct);
            var templates = HeroContent.Templates.Where(x => x.Season <= (secondSeason ? 2 : 1)).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
            Require(templates.Length > 0, "CONTENT_UNAVAILABLE");
            // Temporary equal chance per template. Selected only by the server and saved in
            // the command receipt; a retry never rolls or charges a second time.
            var template = templates[System.Security.Cryptography.RandomNumberGenerator.GetInt32(templates.Length)];
            var hero = await db.PlayerHeroes.SingleOrDefaultAsync(x => x.PlayerId == player.Id && x.TemplateId == template.Id, ct);
            bool duplicate = hero is not null;
            if (hero is null)
                hero = PlayerHeroOwnership.Create(db, player.Id, template.Id, template.Version, template.Rarity, now).Hero!;
            else
            {
                var fragments = await db.PlayerHeroFragments.SingleOrDefaultAsync(x => x.HeroId == hero.Id, ct);
                if (fragments is null) db.PlayerHeroFragments.Add(new() { HeroId = hero.Id, Amount = CompletionBalance.Data.DuplicateFragments });
                else fragments.Amount = checked(fragments.Amount + CompletionBalance.Data.DuplicateFragments);
            }
            Require(hero is not null, "CONTENT_UNAVAILABLE");
            player.Platinum -= CompletionBalance.Data.SummonPlatinum;
            return new { heroId = hero!.Id, templateId = template.Id, duplicate,
                fragments = duplicate ? CompletionBalance.Data.DuplicateFragments : 0,
                paidPlatinum = CompletionBalance.Data.SummonPlatinum, provisional = CompletionBalance.Data.Version };
        }
        var owned = await db.PlayerHeroes.SingleOrDefaultAsync(x => x.Id == request.TargetId && x.PlayerId == player.Id, ct);
        Require(owned is not null, "NOT_FOUND");
        Require(owned!.Stars < PlayerHero.MaxStars, "MAX_STARS_REACHED");
        Require(int.TryParse(request.Value, out var expected) && expected == owned.Stars, "STAR_MISMATCH");
        Require(!await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == player.Id && x.Kind == "heal" &&
            x.TargetId == owned.Id && x.Status != "claimed", ct), "HERO_HEALING");
        var wallet = await db.PlayerHeroFragments.SingleOrDefaultAsync(x => x.HeroId == owned.Id, ct);
        var cost = checked(owned.Stars * CompletionBalance.Data.StarFragmentsPerCurrentStar); // Explicit temporary balance, not workbook provenance.
        Require(wallet is not null && wallet.Amount >= cost, "INSUFFICIENT_RESOURCES");
        wallet!.Amount -= cost;
        owned.Stars++;
        return new { heroId = owned.Id, stars = owned.Stars, fragmentsSpent = cost, provisional = "hero-stars.v1" };
    }
}
