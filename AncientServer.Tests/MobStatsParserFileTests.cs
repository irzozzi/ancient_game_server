using System.IO;
using System.Security.Cryptography;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D09: проверки разбора на реальной книге «характеристики мобы.xlsx» (лист
/// «Аналитика общая»). Книга только читается; тест сверяет SHA-256 до и после.
/// Ожидаемые значения — MOB-STATS-SPEC.md §3.1 и §10 (M-EX1…M-EX7).
/// </summary>
[Trait("Category", "Content")]
public class MobStatsParserFileTests
{
    // SHA-256 книги из ai-memory/sources.json.
    private const string ExpectedSha256 = "5c3ebc93b3b7e956b67be8982983c17c530dffc1c04db60d013f74a7519328a6";

    private const string FourContinents = "Матория/Гранивент/Термалия/Лумания";

    private static MobStatsRecord Find(MobStatsResult result, int campLevel, string territory, MobClass mobClass) =>
        Assert.Single(result.Records, record =>
            record.CampLevel == campLevel
            && string.Equals(record.TerritoryLabel, territory, StringComparison.Ordinal)
            && record.MobClass == mobClass);

    [MobXlsxFact]
    public void ParseFile_StrengthSheet_Returns240ProfilesWithoutErrors()
    {
        var result = MobStatsSheetParser.ParseFile(MobMaterials.RequirePath());

        Assert.Equal(MobStatsSheetParser.SheetName, result.SheetName);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);

        // 60 строк листа × 4 класса.
        Assert.Equal(240, result.Records.Count);
        Assert.Equal(60, result.Records.Select(record => record.SourceRow).Distinct().Count());
        Assert.Equal(
            Enumerable.Range(1, 55),
            result.Records.Select(record => record.CampLevel).Distinct().OrderBy(level => level));

        // 12 блоков территории: 11 номерных + «Центр».
        Assert.Equal(12, result.Records.Select(record => record.TerritoryLabel).Distinct().Count());
        Assert.Equal(2, result.Records.Select(record => record.ContinentGroup).Distinct().Count());
        Assert.DoesNotContain(result.Records, record =>
            record.ContinentGroup == FourContinents
            && record.TerritoryLabel == "Центр"
            && record.TerritoryLevel is not null);

        // Уровень территории не совпадает с уровнем лагеря: на территорию 5 лагерей (M-03).
        var territory1 = result.Records.Where(record => record.TerritoryLabel == "Территория 1").ToList();
        Assert.Equal(5, territory1.Select(record => record.CampLevel).Distinct().Count());
        Assert.All(territory1, record => Assert.Equal(1, record.TerritoryLevel));

        // Домен профиля моба по всей книге.
        Assert.Equal(1, result.Records.Min(record => record.MobLevel));
        Assert.Equal(220, result.Records.Max(record => record.MobLevel));
        Assert.Equal(11, result.Records.Max(record => record.MobStars));
        Assert.All(result.Records, record => Assert.True(record.Strength > 0m));
    }

    [MobXlsxFact]
    public void ParseFile_BookExamples_MatchSpecValues()
    {
        var result = MobStatsSheetParser.ParseFile(MobMaterials.RequirePath());

        // M-EX1, строка 2.
        Assert.Equal(195.4272m, Find(result, 1, "Территория 1", MobClass.Warrior).Strength);
        Assert.Equal(181.28m, Find(result, 1, "Территория 1", MobClass.Hunter).Strength);
        Assert.Equal(165.6384m, Find(result, 1, "Территория 1", MobClass.Sorcerer).Strength);
        Assert.Equal(160.544m, Find(result, 1, "Территория 1", MobClass.Healer).Strength);

        // M-EX2, строка 4.
        var warriorCamp3 = Find(result, 3, "Территория 1", MobClass.Warrior);
        Assert.Equal(257.743543900938m, warriorCamp3.Strength);
        Assert.Equal(10, warriorCamp3.MobLevel);
        Assert.Equal(1, warriorCamp3.MobStars);
        Assert.Equal(MobRarity.Green, warriorCamp3.MobRarity);

        // M-EX3, строка 7.
        var healerCamp6 = Find(result, 6, "Территория 2", MobClass.Healer);
        Assert.Equal(319.030164565737m, healerCamp6.Strength);
        Assert.Equal(20, healerCamp6.MobLevel);
        Assert.Equal(2, healerCamp6.MobStars);

        // M-EX4, строка 21.
        Assert.Equal(3645.19507255296m, Find(result, 20, "Территория 4", MobClass.Warrior).Strength);

        // M-EX7, строка 61.
        var lastHealer = Find(result, 55, "Территория 11", MobClass.Healer);
        Assert.Equal(907656.631685698m, lastHealer.Strength);
        Assert.Equal(220, lastHealer.MobLevel);
        Assert.Equal(11, lastHealer.MobStars);
        Assert.Equal("H61", lastHealer.StrengthCell);
    }

    [MobXlsxFact]
    public void ParseFile_SameCampLevelOnTwoTerritories_IsNotDuplicated()
    {
        var result = MobStatsSheetParser.ParseFile(MobMaterials.RequirePath());

        // M-EX5 / M-EX6: лагерь 26 есть и в «Центр», и в «Территория 6».
        var center = Find(result, 26, "Центр", MobClass.Warrior);
        var ethelius = Find(result, 26, "Территория 6", MobClass.Warrior);

        Assert.Null(center.TerritoryLevel);
        Assert.Equal(6, ethelius.TerritoryLevel);
        Assert.Equal(MobRarity.Green, center.MobRarity);
        Assert.Equal(MobRarity.Blue, ethelius.MobRarity);
        Assert.Equal(8618.49618074068m, center.Strength);
        Assert.Equal(11578.5730338079m, ethelius.Strength);
        Assert.NotEqual(center.ContinentGroup, ethelius.ContinentGroup);
    }

    [MobXlsxFact]
    public void ParseFile_RealWorkbook_DoesNotChangeOriginal()
    {
        string path = MobMaterials.RequirePath();
        byte[] before = File.ReadAllBytes(path);
        DateTime lastWriteBefore = File.GetLastWriteTimeUtc(path);
        string hashBefore = Convert.ToHexString(SHA256.HashData(before)).ToLowerInvariant();

        MobStatsSheetParser.ParseFile(path);

        byte[] after = File.ReadAllBytes(path);
        string hashAfter = Convert.ToHexString(SHA256.HashData(after)).ToLowerInvariant();

        Assert.Equal(hashBefore, hashAfter);
        Assert.Equal(lastWriteBefore, File.GetLastWriteTimeUtc(path));
        Assert.Equal(ExpectedSha256, hashAfter);
    }

    [MobXlsxFact]
    public void ParseFile_MissingSheet_ReturnsSheetErrorWithAvailableSheets()
    {
        const string missingSheet = "Нет такого листа";

        var result = MobStatsSheetParser.ParseFile(MobMaterials.RequirePath(), missingSheet);

        Assert.False(result.IsValid);
        Assert.Equal(missingSheet, result.SheetName);
        var error = Assert.Single(result.Errors);
        Assert.Equal(MobStatsErrorCodes.SheetMissing, error.Code);
        Assert.Equal(missingSheet, error.Sheet);
        Assert.Equal(string.Empty, error.Cell);
        Assert.Contains("Аналитика общая", error.Message, StringComparison.Ordinal);
        Assert.Contains("Воитель (Warrior)", error.Message, StringComparison.Ordinal);
        Assert.Empty(result.Records);
    }
}
