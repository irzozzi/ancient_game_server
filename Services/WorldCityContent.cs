using System.Text.Json;
namespace AncientServer.Services;

internal sealed record WorldCityDefinition(string Id, int SourceId, int ContinentId, int Level, string Name, string Buff, string SourceCell);
internal sealed record WorldCityDocument(string Version, string Source, string Sha256, WorldCityDefinition[] Items);
internal static class WorldCityContent
{
    public static WorldCityDocument Data { get; } = Load();
    private static WorldCityDocument Load()
    {
        using var stream = typeof(WorldCityContent).Assembly.GetManifestResourceStream("AncientServer.Content.world-cities.v1.json")!;
        var data = JsonSerializer.Deserialize<WorldCityDocument>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (data.Items.Length != 480 || data.Items.Select(x => x.Id).Distinct().Count() != 480 ||
            data.Items.Any(x => x.Level is < 1 or > 5 || x.ContinentId is < 1 or > 4 || string.IsNullOrWhiteSpace(x.Name)))
            throw new InvalidOperationException("Invalid runtime city catalog");
        return data;
    }
}
