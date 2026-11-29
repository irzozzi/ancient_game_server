using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal sealed record MarketOffer(string Id, string Name, string Category, string Item, int Amount,
    string Currency, int Price, bool Provisional = false);

internal static class MarketCatalog
{
    public static IReadOnlyList<MarketOffer> Offers { get; } = Build();

    private static List<MarketOffer> Build()
    {
        var offers = new List<MarketOffer>();
        foreach (var book in AdventureContent.Data.Summons)
            offers.Add(new("book-" + book.Id, book.Name, "summon", book.Item, 1, "donation", book.Donation));
        foreach (var boost in AdventureContent.Data.Boosters)
            offers.Add(new("boost-" + boost.Id, "Ускорение " + boost.Name, "boost", "booster-" + boost.Id, 1, "donation", boost.Donation));
        foreach (var pack in AdventureContent.Data.ResourcePacks)
        {
            offers.Add(new("platinum-" + pack.Amount, "Платина", "resources", "platinum", pack.Amount, "donation", pack.Donation, true));
            offers.Add(new("spirit-" + pack.Amount, "Энергия духа", "resources", "spirit", pack.Amount, "donation", pack.Donation, true));
        }
        offers.Add(new("badge", "Значок развития", "development", "badge", 1, "platinum", CompletionBalance.Data.BadgePlatinum, true));
        return offers;
    }
}

internal static partial class EstateCommands
{
    private static async Task<object> PurchaseAsync(AncientGameContext db, Player player, EstateCommand request, CancellationToken ct)
    {
        var offer = MarketCatalog.Offers.SingleOrDefault(offer => offer.Id == request.TargetId);
        Require(offer is not null, "OFFER_UNAVAILABLE");
        Require(int.TryParse(request.Value, out int quantity) && quantity is >= 1 and <= 10, "INVALID_REQUEST");
        int cost = checked(offer!.Price * quantity);
        int amount = checked(offer.Amount * quantity);
        if (offer.Item == "badge")
            await BuyBadgeAsync(db, player, request.Value, ct);
        else
        {
            Require(player.DonationCoins >= cost, "INSUFFICIENT_RESOURCES");
            player.DonationCoins -= cost;
            if (offer.Item == "platinum") player.Platinum = checked(player.Platinum + amount);
            else if (offer.Item == "spirit") player.SpiritEnergy = checked(player.SpiritEnergy + amount);
            else
            {
                var inventory = await InventoryAsync(db, player.Id, offer.Item, ct);
                inventory.Amount = checked(inventory.Amount + amount);
            }
        }
        return new { offer.Id, offer.Item, amount, paid = cost, offer.Currency };
    }

    private static async Task<object> SummonAsync(AncientGameContext db, Player player, EstateCommand request,
        DateTime now, CancellationToken ct)
    {
        Require(request.TargetId == "", "INVALID_REQUEST");
        var book = AdventureContent.Data.Summons.SingleOrDefault(book => book.Id == request.Value);
        Require(book is not null, "SUMMON_TYPE_REQUIRED");
        var ticket = await InventoryAsync(db, player.Id, book!.Item, ct);
        Require(ticket.Amount > 0, "BOOK_REQUIRED");
        bool secondSeason = await db.Continents.AnyAsync(x => x.IsCentral && x.IsAvailable, ct);
        var templates = HeroContent.Templates.Where(x => x.Season <= (secondSeason ? 2 : 1)).ToLookup(hero => hero.Rarity);
        Require(book.Odds.All(odds => templates.Contains(odds.Rarity)), "CONTENT_UNAVAILABLE");
        int roll = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10000);
        int rarity = book.Odds.First(odds => (roll -= odds.Weight) < 0).Rarity;
        var pool = templates[rarity].ToArray();
        var template = pool[System.Security.Cryptography.RandomNumberGenerator.GetInt32(pool.Length)];
        var hero = await db.PlayerHeroes.SingleOrDefaultAsync(x => x.PlayerId == player.Id && x.TemplateId == template.Id, ct);
        bool duplicate = hero is not null;
        int fragments = duplicate ? CompletionBalance.Data.DuplicateFragments : 0;
        if (hero is null)
        {
            hero = PlayerHeroOwnership.Create(db, player.Id, template.Id, template.Version, template.Rarity, now).Hero;
            Require(hero is not null, "CONTENT_UNAVAILABLE");
        }
        else
        {
            var wallet = await db.PlayerHeroFragments.SingleOrDefaultAsync(x => x.HeroId == hero.Id, ct);
            if (wallet is null) db.PlayerHeroFragments.Add(new() { HeroId = hero.Id, Amount = fragments });
            else wallet.Amount = RewardBalance.Add(wallet.Amount, fragments);
        }
        ticket.Amount--;
        return new { heroId = hero!.Id, templateId = template.Id, duplicate, fragments, book = book.Id, remaining = ticket.Amount, rarity };
    }
}
