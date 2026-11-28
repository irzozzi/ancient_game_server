using System.Reflection;
using System.Text.Json;

namespace AncientServer.Services;

internal sealed record HeroTemplate(string Id, int Version, string Name, string HeroClass, int Rarity, int SourceRow, string Kind = "", int Season = 1);
internal sealed record HeroCostRow(int TargetLevel, int ShardTier, int Shards, int Badges, int[] FragmentsByRarity, bool IsProvisional);

internal static class HeroContent
{
    public static IReadOnlyList<HeroTemplate> Templates { get; } = Array.AsReadOnly(Read<HeroTemplate>("hero-templates.v1.json"));
    public static IReadOnlyList<HeroCostRow> Costs { get; } = Array.AsReadOnly(Read<HeroCostRow>("hero-level-costs.v1.json"));
    public static HeroTemplate? Find(string id, int version) => Templates.SingleOrDefault(t => t.Id == id && t.Version == version);
    private static T[] Read<T>(string name)
    {
        var assembly = typeof(HeroContent).Assembly;
        using var stream = assembly.GetManifestResourceStream("AncientServer.Content." + name)
            ?? throw new InvalidOperationException("Missing embedded hero content: " + name);
        return JsonSerializer.Deserialize<T[]>(stream) ?? throw new InvalidOperationException("Invalid hero content");
    }
}
