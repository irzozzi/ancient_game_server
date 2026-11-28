using System.Text.Json;
namespace AncientServer.Services;

internal sealed record EstateExtraLevel(int Level, int HeroLevelLimit, int Squads, int HelpSeconds, int HelpLimit,
    decimal GarrisonAttack, decimal GarrisonHealth, int GarrisonWaves, bool ProvisionalExtension, string Source);
internal sealed record EstateExtraRecipe(int Level, int Tier, int Unlock, int Amount, int Spirit, int Donation, int Seconds, decimal Speed, string Source);
internal sealed record EstateExtraDocument(string Version, EstateExtraLevel[] Levels, EstateExtraRecipe[] Recipes, EstateContentSource[] Sources, EstateResearchDefinition[] Research, EstateExtraRecipe[] SpecialRecipes);
internal static class EstateExtraContent
{
    public static EstateExtraDocument Data { get; } = Load();
    public static EstateExtraLevel Level(int level) => Data.Levels.Single(x => x.Level == level);
    private static EstateExtraDocument Load()
    {
        using var stream = typeof(EstateExtraContent).Assembly.GetManifestResourceStream("AncientServer.Content.estate-extras.v1.json")!;
        var data = JsonSerializer.Deserialize<EstateExtraDocument>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (data.Levels.Length != 35 || data.Recipes.Length != 210 || data.Levels.Any(x => x.HeroLevelLimit is < 1 or > 250 || x.HelpSeconds <= 0 || x.HelpLimit <= 0) ||
            data.Recipes.Any(x => x.Amount <= 0 || x.Spirit < 0 || x.Donation < 0 || x.Seconds <= 0)) throw new InvalidOperationException("Invalid extra estate content");
        return data;
    }
}
