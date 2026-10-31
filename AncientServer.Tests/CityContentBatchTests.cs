using System;
using System.Collections.Generic;
using System.Linq;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D05: сборка пакета городов, стабильные ID и отпечаток содержимого. Без БД и без XLSX:
/// вход — ячейки в памяти (CitySheetParser.ParseRows), как в тестах D04.
/// </summary>
public class CityContentBatchTests
{
    private const string Sheet = CitySheetParser.SheetName;
    private const string SourceFile = "Города.xlsx";
    private const string SourceSha = "0e06e7634a5d867e5281e8d472f6ee10400922258b7c21df519a3bd56b758b16";

    [Theory]
    [InlineData("Триград", "trigrad")]
    [InlineData("Вихревод", "vikhrevod")]
    [InlineData("ВолчийБор", "volchiybor")]
    [InlineData("Щука", "shchuka")]
    [InlineData("Ёж", "ezh")]
    [InlineData("Матория (Макошь)", "matoriya-makosh")]
    [InlineData("  Плетиград  ", "pletigrad")]
    [InlineData("Ткачебор-2", "tkachebor-2")]
    public void Slugify_UsesSchemaTransliteration(string name, string expectedSlug)
    {
        Assert.Equal(expectedSlug, CityContentBatchBuilder.Slugify(name));
    }

    [Fact]
    public void BuildId_HasCityPrefixAndLatinOnlySlug()
    {
        Assert.Equal("cities.city.trigrad", CityContentBatchBuilder.BuildId("Триград"));
    }

    [Fact]
    public void Build_ParsedRow_AssignsStableIdentifiersAndSourceReference()
    {
        var batch = Build(new SheetGrid().Row(
            3, "1 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск"));

        Assert.True(batch.IsValid, string.Join("; ", batch.Errors));
        Assert.Equal(4, batch.Items.Count);
        Assert.Equal(
            new[]
            {
                "cities.city.trigrad", "cities.city.vikhrevod",
                "cities.city.toplivin", "cities.city.radomirsk"
            },
            batch.Items.Select(item => item.Id));
        Assert.Equal(new[] { 1, 2, 3, 4 }, batch.Items.Select(item => item.ContinentId));
        Assert.Equal(new[] { "U3", "V3", "W3", "X3" }, batch.Items.Select(item => item.SourceCell));
        Assert.All(batch.Items, item =>
        {
            Assert.Equal(1, item.Level);
            Assert.Equal(1, item.SourceId);
            Assert.Equal("сила атаки +4% воитель", item.Buff);
        });

        Assert.Equal(64, batch.Digest.Length);
        Assert.Equal("cities-" + batch.Digest[..12], batch.VersionLabel);
        Assert.Equal(SourceFile, batch.SourceFileName);
        Assert.Equal(SourceSha, batch.SourceSha256);
    }

    [Fact]
    public void Build_SameContent_ProducesSameDigestAndVersion()
    {
        var first = Build(new SheetGrid().Row(3, "1 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск"));
        var second = Build(new SheetGrid().Row(3, "1 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск"));

        Assert.Equal(first.Digest, second.Digest);
        Assert.Equal(first.VersionLabel, second.VersionLabel);
    }

    [Fact]
    public void ComputeDigest_IsIndependentOfItemOrder()
    {
        var items = new List<CityContentItem>
        {
            new() { Id = "cities.city.b", SourceId = 1, Level = 1, ContinentId = 2, Name = "Б", Buff = "бафф" },
            new() { Id = "cities.city.a", SourceId = 1, Level = 1, ContinentId = 1, Name = "А", Buff = "бафф" }
        };

        string forward = CityContentBatchBuilder.ComputeDigest(items);
        string reverse = CityContentBatchBuilder.ComputeDigest(items.AsEnumerable().Reverse().ToList());

        Assert.Equal(forward, reverse);
    }

    [Fact]
    public void ComputeDigest_ChangesWhenContentChanges()
    {
        var original = new List<CityContentItem>
        {
            new() { Id = "cities.city.a", SourceId = 1, Level = 1, ContinentId = 1, Name = "А", Buff = "бафф 1" }
        };
        var changed = new List<CityContentItem>
        {
            new() { Id = "cities.city.a", SourceId = 1, Level = 1, ContinentId = 1, Name = "А", Buff = "бафф 2" }
        };

        Assert.NotEqual(
            CityContentBatchBuilder.ComputeDigest(original),
            CityContentBatchBuilder.ComputeDigest(changed));
    }

    [Fact]
    public void Build_TwoNamesWithSameSlug_ReportsDuplicateAndBlocksPackage()
    {
        // «Еж» и «Ёж» дают один slug ezh; по §4.2.5 это ошибка, а не автоматический суффикс.
        var batch = Build(new SheetGrid().Row(3, "1 уровень", "1", "Еж", "Ёж", "В", "Г"));

        Assert.False(batch.IsValid);
        var error = Assert.Single(batch.Errors, item => item.Code == CityContentErrorCodes.SlugDuplicate);
        Assert.Equal("V3", error.Cell);
        Assert.Contains("cities.city.ezh", error.Message);
        Assert.Equal(3, batch.Items.Count);
    }

    [Fact]
    public void Build_ParseErrors_AreCarriedAndBlockPackage()
    {
        var batch = Build(new SheetGrid().Row(3, "6 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск"));

        Assert.False(batch.IsValid);
        Assert.Contains(batch.Errors, error => error.Code == CityImportErrorCodes.LevelOutOfRange);
        Assert.Contains(batch.Errors, error => error.Code == CityContentErrorCodes.EmptyPackage);
        Assert.Empty(batch.Items);
    }

    [Fact]
    public void Build_EmptySheet_ReportsEmptyPackage()
    {
        var batch = Build(new SheetGrid());

        Assert.False(batch.IsValid);
        Assert.Contains(batch.Errors, error => error.Code == CityContentErrorCodes.EmptyPackage);
    }

    [Fact]
    public void Build_OverlongNameOrBuff_ReportsFieldOverflow()
    {
        var longName = new string('А', CityContentBatchBuilder.MaxNameLength + 1);
        var longBuff = new string('б', CityContentBatchBuilder.MaxBuffLength + 1);

        var nameBatch = Build(new SheetGrid().Row(3, "1 уровень", "1", longName, "Б", "В", "Г"));
        Assert.Contains(nameBatch.Errors, error => error.Code == CityContentErrorCodes.NameTooLong);

        var buffBatch = Build(new SheetGrid().Row(3, "1 уровень", "1", "А", "Б", "В", "Г", longBuff));
        Assert.Contains(buffBatch.Errors, error => error.Code == CityContentErrorCodes.BuffTooLong);
        Assert.False(buffBatch.IsValid);
    }

    [Theory]
    [InlineData("ancient_game_test", true)]
    [InlineData("ancient_game_test_d05", true)]
    [InlineData("ancient_game", false)]
    [InlineData("ancient_game_test_prod", false)]
    [InlineData("ancient_game_test_live", false)]
    [InlineData("postgres", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsIsolatedTestDatabaseName_AllowsOnlyTestContour(string? databaseName, bool expected)
    {
        Assert.Equal(expected, CityContentApplier.IsIsolatedTestDatabaseName(databaseName));
    }

    private static CityContentBatch Build(SheetGrid grid)
    {
        var parseResult = CitySheetParser.ParseRows(Sheet, grid.Build());
        return CityContentBatchBuilder.Build(parseResult, SourceFile, SourceSha);
    }
}
