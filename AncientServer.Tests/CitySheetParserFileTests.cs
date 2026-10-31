using System.IO;
using System.Security.Cryptography;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D04: проверки разбора на реальной книге «Города.xlsx» (лист «Города версия 2»).
/// Книга только читается; тест сверяет SHA-256 до и после. Без доступного оригинала
/// тесты помечаются Skipped, см. <see cref="CityXlsxFactAttribute"/>.
/// </summary>
[Trait("Category", "Content")]
public class CitySheetParserFileTests
{
    // SHA-256 книги из ai-memory/sources.json, подтверждён в D03 (CITY-IMPORT-MAP.md §1).
    private const string ExpectedSha256 = "0e06e7634a5d867e5281e8d472f6ee10400922258b7c21df519a3bd56b758b16";

    [CityXlsxFact]
    public void ParseFile_Version2Sheet_Returns480CitiesWithoutErrors()
    {
        var result = CitySheetParser.ParseFile(CityMaterials.RequirePath());

        Assert.Equal(CitySheetParser.SheetName, result.SheetName);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        Assert.Equal(480, result.Cities.Count);

        Assert.Equal(120, result.Cities.Select(city => city.SourceId).Distinct().Count());
        Assert.Equal(
            Enumerable.Range(1, 120),
            result.Cities.Select(city => city.SourceId).Distinct().OrderBy(id => id));
        Assert.Equal(480, result.Cities.Select(city => city.Name).Distinct(StringComparer.Ordinal).Count());

        for (int continent = 1; continent <= 4; continent++)
            Assert.Equal(120, result.Cities.Count(city => city.ContinentId == continent));

        var expectedByLevel = new Dictionary<int, int> { [1] = 144, [2] = 120, [3] = 96, [4] = 72, [5] = 48 };
        foreach (var pair in expectedByLevel)
            Assert.Equal(pair.Value, result.Cities.Count(city => city.Level == pair.Key));

        var first = Assert.Single(result.Cities, city => city.SourceId == 1 && city.ContinentId == 1);
        Assert.Equal(1, first.Level);
        Assert.Equal("Триград", first.Name);
        Assert.Equal("Восстановление здоровья + 15 охотник", first.Buff);
        Assert.Equal("S3", first.LevelCell);
        Assert.Equal("T3", first.SourceIdCell);
        Assert.Equal("U3", first.NameCell);
        Assert.Equal("Y3", first.BuffCell);

        // Строка 5 книги: «макс здоровье +4%  воитель» — двойной пробел сохраняется дословно.
        const string doubleSpaceBuff = "макс здоровье +4%  воитель";
        Assert.Equal(4, result.Cities.Count(city => city.SourceId == 3 && city.Buff == doubleSpaceBuff));
    }

    [CityXlsxFact]
    public void ParseFile_RealWorkbook_DoesNotChangeOriginal()
    {
        string path = CityMaterials.RequirePath();
        byte[] before = File.ReadAllBytes(path);
        DateTime lastWriteBefore = File.GetLastWriteTimeUtc(path);
        string hashBefore = Convert.ToHexString(SHA256.HashData(before)).ToLowerInvariant();

        CitySheetParser.ParseFile(path);

        byte[] after = File.ReadAllBytes(path);
        string hashAfter = Convert.ToHexString(SHA256.HashData(after)).ToLowerInvariant();

        Assert.Equal(hashBefore, hashAfter);
        Assert.Equal(lastWriteBefore, File.GetLastWriteTimeUtc(path));
        Assert.Equal(ExpectedSha256, hashAfter);
    }

    [CityXlsxFact]
    public void ParseFile_MissingSheet_ReturnsSheetErrorWithAvailableSheets()
    {
        const string missingSheet = "Нет такого листа";

        var result = CitySheetParser.ParseFile(CityMaterials.RequirePath(), missingSheet);

        Assert.False(result.IsValid);
        Assert.Equal(missingSheet, result.SheetName);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.SheetMissing, error.Code);
        Assert.Equal(missingSheet, error.Sheet);
        Assert.Equal(string.Empty, error.Cell);
        Assert.Contains("Города версия 2", error.Message, StringComparison.Ordinal);
        Assert.Contains("Города версия 1", error.Message, StringComparison.Ordinal);
        Assert.Empty(result.Cities);
    }
}
