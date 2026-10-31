using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D12: проверка манифеста на реальных книгах «Города.xlsx» и «характеристики мобы.xlsx».
/// Книги только читаются; мир и БД не запускаются.
/// </summary>
public class ContentManifestFileTests
{
    private static readonly Regex MobIdPattern = new(
        @"^mobs\.mob\.(warrior|hunter|sorcerer|healer)-(territory-\d+|center)-camp-\d+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static ContentManifest Build() =>
        ContentManifestBuilder.BuildFromFiles(CityMaterials.RequirePath(), MobMaterials.RequirePath());

    private static ContentValidationReport Validate(ContentManifest manifest) =>
        ContentPackageValidator.Validate(manifest, ContentMaterials.ReadSourceHashes());

    [ContentXlsxFact]
    public void Build_RealBooks_ProducesManifestWithExpectedCounts()
    {
        var manifest = Build();
        var report = Validate(manifest);

        Assert.Equal(5, manifest.Sets.Count);

        var cities = report.Find(ContentSetNames.Cities)!;
        Assert.Equal(480, cities.ParsedCount);
        Assert.Equal(478, cities.Items.Count);
        Assert.Equal(2, cities.Diagnostics.Count);
        Assert.All(cities.Diagnostics, diagnostic => Assert.Equal("SLUG_DUPLICATE", diagnostic.Code));
        Assert.Equal(ContentSetStage.Parsed, cities.Stage);
        Assert.Equal(ContentSetStatus.Draft, cities.Status);
        Assert.StartsWith("cities-", cities.VersionLabel);
        Assert.Equal(64, cities.Digest.Length);
        Assert.Equal(cities.Digest, ContentPackageValidator.ComputeDigest(cities.Items));

        var mobs = report.Find(ContentSetNames.Mobs)!;
        Assert.Equal(240, mobs.ParsedCount);
        Assert.Equal(240, mobs.Items.Count);
        Assert.Empty(mobs.Diagnostics);
        Assert.Equal(ContentSetStage.Parsed, mobs.Stage);
        Assert.Equal(ContentSetStatus.Draft, mobs.Status);
        Assert.Contains("strength", mobs.UnconfirmedPaths);
        Assert.StartsWith("mobs-", mobs.VersionLabel);
        Assert.Equal(mobs.Digest, ContentPackageValidator.ComputeDigest(mobs.Items));
        Assert.Equal(240, mobs.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(240, mobs.Items.Select(item => item.NaturalKey).Distinct().Count());

        Assert.Equal(720, report.ParsedCount);
        Assert.Equal(718, report.CheckedCount);
        Assert.Equal(0, report.ImportedCount);
        Assert.Equal(2, report.ErrorCount);
        Assert.DoesNotContain(report.Sets, set => set.Stage == ContentSetStage.Imported);
        Assert.Equal(2, report.Issues.Count(issue =>
            issue.Code == ContentValidationCodes.LinkUnresolved));
        Assert.DoesNotContain(report.Issues, issue =>
            issue.Code == ContentValidationCodes.IdCollision);
        Assert.DoesNotContain(report.Issues, issue =>
            issue.Code == ContentValidationCodes.DigestMismatch);
        Assert.DoesNotContain(report.Issues, issue =>
            issue.Code == ContentValidationCodes.SourceHashMismatch);
    }

    [ContentXlsxFact]
    public void Build_RealBooks_CityDigestMatchesD05Batch()
    {
        var batch = CityContentBatchBuilder.BuildFromFile(CityMaterials.RequirePath());
        var cities = Validate(Build()).Find(ContentSetNames.Cities)!;

        Assert.Equal(478, batch.Items.Count);
        Assert.Equal(2, batch.Errors.Count);
        Assert.Equal(batch.VersionLabel, cities.VersionLabel);
        Assert.Equal(batch.Digest, cities.Digest);
        Assert.Equal(batch.Digest, ContentPackageValidator.ComputeDigest(cities.Items));
    }

    [ContentXlsxFact]
    public void Build_RealBooks_MobIdsMatchSpec()
    {
        var ids = Validate(Build()).Find(ContentSetNames.Mobs)!.Items
            .Select(item => item.Id)
            .ToList();

        Assert.All(ids, id => Assert.Matches(MobIdPattern, id));
        Assert.Equal(240, ids.Distinct().Count());
        Assert.Contains("mobs.mob.warrior-territory-1-camp-1", ids);
        Assert.Contains("mobs.mob.healer-center-camp-26", ids);
        Assert.Contains("mobs.mob.sorcerer-territory-6-camp-26", ids);
    }

    [ContentXlsxFact]
    public void Build_RealBooks_DoesNotModifyOriginals()
    {
        string cityPath = CityMaterials.RequirePath();
        string mobPath = MobMaterials.RequirePath();
        string cityBefore = FileSha256(cityPath);
        string mobBefore = FileSha256(mobPath);

        _ = ContentManifestBuilder.BuildFromFiles(cityPath, mobPath);

        Assert.Equal(cityBefore, FileSha256(cityPath));
        Assert.Equal(mobBefore, FileSha256(mobPath));
    }

    [ContentXlsxFact]
    public void Build_RealBooks_SourceHashesMatchSourcesJson()
    {
        var hashes = ContentMaterials.ReadSourceHashes();
        Assert.True(hashes.Count >= 9);

        var report = ContentPackageValidator.Validate(Build(), hashes);

        Assert.Equal(hashes["Города.xlsx"],
            report.Find(ContentSetNames.Cities)!.Sources.Single().Sha256);
        Assert.Equal(hashes["характеристики мобы.xlsx"],
            report.Find(ContentSetNames.Mobs)!.Sources.Single().Sha256);
        Assert.DoesNotContain(report.Issues, issue =>
            issue.Code == ContentValidationCodes.SourceHashMismatch);
    }

    [ContentXlsxFact]
    public void Build_RealBooks_SpecSetsAreNotImported()
    {
        var report = Validate(Build());

        foreach (string contentSet in new[]
                 {
                     ContentSetNames.Heroes,
                     ContentSetNames.Skills,
                     ContentSetNames.Buildings
                 })
        {
            var set = report.Find(contentSet)!;
            Assert.Equal(ContentSetStage.Spec, set.Stage);
            Assert.Empty(set.Items);
            Assert.Equal(0, set.ParsedCount);
            Assert.Equal(0, set.Version);
            Assert.Equal(string.Empty, set.Digest);
        }

        string text = report.ToText();
        Assert.Contains("skills: — (только спецификация)", text);
        Assert.Contains("buildings: — (только спецификация)", text);
        Assert.Contains("heroes: — (только спецификация)", text);
        Assert.Contains("не импортирован", text);
    }

    [ContentXlsxFact]
    public void Build_RealBooks_ReportsUnresolvedContinentNames()
    {
        var issues = Validate(Build()).Issues
            .Where(issue => issue.Code == ContentValidationCodes.LinkUnresolved)
            .ToList();

        Assert.Contains(issues, issue => issue.Message.Contains("Лумания"));
        Assert.Contains(issues, issue => issue.Message.Contains("Этелий"));
    }

    private static string FileSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return System.Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
