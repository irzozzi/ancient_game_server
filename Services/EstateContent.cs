using System.Text.Json;

namespace AncientServer.Services;

internal sealed record EstateRequirement(string Kind, int Level);
internal sealed record EstateBuildDefinition(string Kind, int Level, int Platinum, int Seconds,
    int Unlock, string Source, bool ProvisionalCurrency, EstateRequirement[] Requirements);
internal sealed record EstateLevelDefinition(int Level, decimal ProductionPerHour, int Storage,
    int HospitalSlots, decimal HealSpeed, string Source);
internal sealed record EstateShardDefinition(int Level, int Amount, int Spirit, int Seconds, decimal Speed, string Source);
internal sealed record EstateResearchDefinition(string Id, string? PredecessorId, string Effect,
    decimal[] Bonuses, int[] PointsPerLevel, string Source, string Name = "", bool ProvisionalDependency = false, bool Enabled = true);
internal sealed record EstateContentSource(string File, string Sha256);
internal sealed record EstateContentDocument(string Version, EstateContentSource[] Sources, EstateBuildDefinition[] Buildings,
    EstateLevelDefinition[] Levels, EstateResearchDefinition[] Research, EstateShardDefinition[] Shards);
internal sealed record EstateProvisional(string Version, int HealSpiritPerMissingPercent,
    int HealSecondsPerMissingPercent, int GuildCreationPlatinum, int GuildMemberLimit, int InitialStorageCapacity,
    string UnlabelledBuildingCurrency, bool GuildOpenJoin, int GuildLeaveCooldownSeconds);

internal static class EstateContent
{
    public static EstateContentDocument Data { get; } = Read<EstateContentDocument>("estate-content.v1.json");
    public static EstateProvisional Provisional { get; } = Read<EstateProvisional>("estate-provisional.v1.json");
    static EstateContent()
    {
        if (Data.Levels.Length != 35 || Data.Levels.Select(x => x.Level).Distinct().Count() != 35 ||
            Data.Levels.Any(x => x.Level is < 1 or > 35 || x.Storage <= 0 || x.ProductionPerHour < 0 || x.HospitalSlots < 1 || x.HealSpeed < 0) ||
            Data.Buildings.Select(x => (x.Kind, x.Level)).Distinct().Count() != Data.Buildings.Length ||
            Data.Buildings.Any(x => x.Level is < 1 or > 35 || x.Platinum < 0 || x.Seconds <= 0 || string.IsNullOrWhiteSpace(x.Source)) ||
            Data.Shards.Length != 35 || Data.Shards.Any(x => x.Amount < 1 || x.Spirit < 0 || x.Seconds <= 0 || x.Speed < 0) ||
            Data.Research.Any(x => x.Bonuses.Length != 5 || x.Bonuses.Any(b => b < 0)) ||
            Provisional.HealSpiritPerMissingPercent < 1 || Provisional.HealSecondsPerMissingPercent < 1 ||
            Provisional.GuildCreationPlatinum < 0 || Provisional.GuildMemberLimit < 1 || Provisional.InitialStorageCapacity < 1 ||
            Provisional.UnlabelledBuildingCurrency != "platinum" || !Provisional.GuildOpenJoin || Provisional.GuildLeaveCooldownSeconds != 0)
            throw new InvalidOperationException("Invalid or unsupported estate content configuration.");
        _ = GuildResearchDomain.Select(new("validation", null, Array.Empty<GuildResearchProgress>(),
            Array.Empty<GuildResearchReceipt>()), ResearchDefinitions, Data.Research[0].Id);
    }
    public static EstateLevelDefinition Level(int level) => Data.Levels.Single(x => x.Level == level);
    public static GuildResearchDefinition[] ResearchDefinitions => EstateExtraContent.Data.Research.Select(x =>
        new GuildResearchDefinition(x.Id, x.PredecessorId, x.PointsPerLevel)).ToArray();
    private static T Read<T>(string name)
    {
        using var stream = typeof(EstateContent).Assembly.GetManifestResourceStream("AncientServer.Content." + name)
            ?? throw new InvalidOperationException("Missing estate content: " + name);
        return JsonSerializer.Deserialize<T>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Invalid estate content: " + name);
    }
}
