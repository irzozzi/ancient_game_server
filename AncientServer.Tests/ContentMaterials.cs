using System.Text.Json;
using AncientServer.Data;

namespace AncientServer.Tests;

// Portable source fingerprints: no dependency on private ai-memory or absolute home paths.
public static class ContentMaterials
{
    public static IReadOnlyDictionary<string, string> ReadSourceHashes()
    {
        using var stream = typeof(AncientGameContext).Assembly.GetManifestResourceStream(
            "AncientServer.Content.source-hashes.v1.json")
            ?? throw new InvalidOperationException("Missing embedded source fingerprints");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().ToDictionary(
            e => e.GetProperty("path").GetString()!,
            e => e.GetProperty("sha256").GetString()!, StringComparer.Ordinal);
    }
}

// Content integration tests need explicit input workbooks; absence must be visible as skip.
public sealed class ContentXlsxFactAttribute : FactAttribute
{
    public ContentXlsxFactAttribute()
    {
        if (CityMaterials.TryResolvePath() is null || MobMaterials.TryResolvePath() is null)
            Skip = "Set ANCIENT_CITY_XLSX and ANCIENT_MOB_XLSX to the authorized source workbooks.";
    }
}
