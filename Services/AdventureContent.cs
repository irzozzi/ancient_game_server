using System.Text.Json;

namespace AncientServer.Services;

internal sealed record CampaignStage(string Id, int Chapter, int Number, int Power, int MinLevel, int MaxLevel,
    string Formation, int Platinum, int Spirit, int Badges, string Source);
internal sealed record RarityOdds(int Rarity, int Weight);
internal sealed record SummonBook(string Id, string Name, int Donation, RarityOdds[] Odds, string Source)
{
    public string Item => "summon-book:" + Id;
}
internal sealed record BoosterOffer(string Id, string Name, int Seconds, int Donation, string Source);
internal sealed record ResourcePack(int Amount, int Donation);
internal sealed record AdventureCatalog(string Version, string Source, string Sha256, int SummonVariant,
    CampaignStage[] Stages, SummonBook[] Summons, BoosterOffer[] Boosters, ResourcePack[] ResourcePacks);

internal static class AdventureContent
{
    public static AdventureCatalog Data { get; } = Load();

    private static AdventureCatalog Load()
    {
        using var source = typeof(AdventureContent).Assembly.GetManifestResourceStream("AncientServer.Content.adventure.v1.json")
            ?? throw new InvalidOperationException("Missing adventure content");
        var data = JsonSerializer.Deserialize<AdventureCatalog>(source, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Invalid adventure content");
        if (data.Stages.Length == 0 || data.Stages.Any(s => s.MinLevel < 1 || s.MaxLevel < s.MinLevel ||
            s.MaxLevel > PlayerHeroLevel || s.Power < 1 || s.Platinum < 0 || s.Spirit < 0 || s.Badges < 0) ||
            data.Stages.Select(s => s.Id).Distinct().Count() != data.Stages.Length ||
            data.Summons.Length != 3 || data.Summons.Any(book => book.Donation <= 0 || book.Odds.Sum(odds => odds.Weight) != 10000 ||
                book.Odds.Any(odds => odds.Weight <= 0 || !Enum.IsDefined((HeroRarity)odds.Rarity))) ||
            data.Boosters.Any(booster => booster.Seconds <= 0 || booster.Donation <= 0) ||
            data.ResourcePacks.Any(pack => pack.Amount <= 0 || pack.Donation <= 0))
            throw new InvalidOperationException("Invalid adventure values");
        return data;
    }

    private const int PlayerHeroLevel = AncientServer.Models.PlayerHero.MaxLevel;
}
