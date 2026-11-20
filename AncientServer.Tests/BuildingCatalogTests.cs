using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AncientServer.Models;
using AncientServer.Services;
using ExcelDataReader;

namespace AncientServer.Tests;

/// <summary>
/// E02-01: каталог одного строительного шага. Проверяются точные ячейки книги `бафы комнат.xlsx`
/// (листы `Стройка стоимость` и `Капище`), перевод минут в секунды, null≠0, ссылки требований,
/// отсутствие цикла и достижимость Капища 2 из стартового состояния.
/// </summary>
[Trait("Category", "Content")]
public class BuildingCatalogTests
{
    private const string WorkbookSha256 = "66ccff3a0c47e4efa34281cec97737d04b19880a32cf34323236078129f63c6f";
    private const string CostSheet = "Стройка стоимость";
    private const string KapishcheSheet = "Капище";

    [Fact]
    public void Catalog_HasVersionDigestAndOnlyFirstBuildStep()
    {
        Assert.Equal("2026-11-17.1", BuildingCatalog.ContentVersion);
        Assert.Equal(64, BuildingCatalog.CatalogHash.Length);
        Assert.Matches("^[0-9a-f]{64}$", BuildingCatalog.CatalogHash);
        Assert.Equal("draft", BuildingCatalog.Document.Status);
        Assert.Equal(5, BuildingCatalog.Items.Count);
        Assert.Contains("cost.amount", BuildingCatalog.UnconfirmedPaths);

        string raw = RawCatalogText();
        Assert.Equal(BuildingCatalog.CatalogHash, BuildingCatalog.ComputeDigest(raw));
        Assert.Empty(ValidateRealCatalog());
    }

    [Fact]
    public void Catalog_Json_RejectsUnknownMembers()
    {
        string raw = RawCatalogText();
        string withUnknownField = raw.Replace(
            "  \"schemaVersion\":",
            "  \"unexpectedField\": 1,\n  \"schemaVersion\":",
            StringComparison.Ordinal);

        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<BuildingCatalogDocument>(
                withUnknownField, BuildingCatalog.SerializerOptions));
    }

    [Fact]
    public void Sources_PointToHashedWorkbookSheets()
    {
        var sources = BuildingCatalog.Sources;
        Assert.Equal(2, sources.Count);
        Assert.Equal(new[] { "sb1", "sb2" }, sources.Select(source => source.SourceId));
        Assert.Equal(new[] { CostSheet, KapishcheSheet }, sources.Select(source => source.Sheet));
        Assert.All(sources, source => Assert.Equal("бафы комнат.xlsx", source.File));
        Assert.All(sources, source =>
            Assert.Equal(ContentMaterials.ReadSourceHashes()["бафы комнат.xlsx"], source.Sha256));
        Assert.Equal(WorkbookSha256, sources[0].Sha256);
    }

    [Fact]
    public void KapishcheTwo_KeepsExactPriceCurrencyAndTime()
    {
        Assert.True(BuildingCatalog.TryGetBuildStep("kapishche", 2, out var item, out var diagnostics));
        Assert.Empty(diagnostics);

        Assert.Equal("buildings.building.kapishche-2", item.Id);
        Assert.Equal("Капище", item.Name);
        Assert.Equal(2, item.Level);

        var cost = Assert.Single(item.Cost);
        Assert.Equal("resource.platinum", cost.Resource);
        Assert.Equal(100, cost.Amount);
        Assert.Equal("sb1!B5", BuildingCatalog.Provenance(item, "cost.amount"));

        Assert.NotNull(item.InstantCost);
        Assert.Equal("resource.donation-coins", item.InstantCost!.Resource);
        Assert.Equal(15, item.InstantCost.Amount);
        Assert.Equal("sb1!C5", BuildingCatalog.Provenance(item, "instantCost.amount"));

        Assert.Equal(60, item.BuildTime);
        Assert.Equal("sb1!D5", BuildingCatalog.Provenance(item, "buildTime"));
        Assert.Equal("sb1!E5", BuildingCatalog.Provenance(item, "buildTime.text"));

        var requirement = Assert.Single(item.Requirements);
        Assert.Equal("buildings.building.khranilishche-1", requirement.Building);
        Assert.Equal(1, requirement.Level);
        Assert.Equal("Нужно Хранилище 1 ур", item.RequirementsText);
        Assert.Equal("sb2!B5", BuildingCatalog.Provenance(item, "requirements"));
        Assert.Equal("sb1!F5", BuildingCatalog.Provenance(item, "requirementsText"));
    }

    [Theory]
    [InlineData("masterskaya-dukha", "buildings.building.masterskaya-dukha-1", "sb1!I4", "Мастерская духа")]
    [InlineData("platinovaya-masterskaya", "buildings.building.platinovaya-masterskaya-1", "sb1!J4", "Платиновый мастерская")]
    [InlineData("khranilishche", "buildings.building.khranilishche-1", "sb1!K4", "Хранилище")]
    public void BaseRoomsLevelOne_KeepExactCells(string slug, string id, string costCell, string name)
    {
        Assert.True(BuildingCatalog.TryGetLevel(slug, 1, out var item));

        Assert.Equal(id, item.Id);
        Assert.Equal(name, item.Name);
        Assert.Equal(1, item.Level);

        var cost = Assert.Single(item.Cost);
        Assert.Null(cost.Resource);
        Assert.Equal(50, cost.Amount);
        Assert.Equal(costCell, BuildingCatalog.Provenance(item, "cost.amount"));

        Assert.Equal(1, item.InstantCost!.Amount);
        Assert.Equal("sb1!M4", BuildingCatalog.Provenance(item, "instantCost.amount"));
        Assert.Equal(3, item.BuildTime);
        Assert.Equal("sb1!N4", BuildingCatalog.Provenance(item, "buildTime"));
        Assert.Equal("sb1!O4", BuildingCatalog.Provenance(item, "buildTime.text"));
    }

    [Theory]
    [InlineData("kapishche", 2, 60)]
    [InlineData("masterskaya-dukha", 1, 3)]
    [InlineData("platinovaya-masterskaya", 1, 3)]
    [InlineData("khranilishche", 1, 3)]
    public void BuildTime_IsSecondsFromBookCell(string slug, int level, int expectedSeconds)
    {
        Assert.True(BuildingCatalog.TryGetLevel(slug, level, out var item));
        Assert.Equal(expectedSeconds, item.BuildTime);
        Assert.NotEqual(0, item.BuildTime);
    }

    [Fact]
    public void KapishcheOne_EmptyCellsStayNull_NotZero()
    {
        Assert.True(BuildingCatalog.TryGet("buildings.building.kapishche-1", out var item));

        Assert.Equal(0, Assert.Single(item.Cost).Amount);
        Assert.Null(item.InstantCost);
        Assert.Null(item.BuildTime);

        Assert.False(BuildingCatalog.TryGetBuildStep("kapishche", 1, out _, out var diagnostics));
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Code == BuildingCatalogCodes.ContentUnavailable && diagnostic.Path == "buildTime");
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Code == BuildingCatalogCodes.ContentUnavailable && diagnostic.Path == "instantCost.amount");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Path == "cost.amount");
    }

    [Fact]
    public void UnconfirmedCurrency_IsDiagnosedInsteadOfGuessed()
    {
        Assert.False(BuildingCatalog.TryGetBuildStep("masterskaya-dukha", 1, out var item, out var diagnostics));

        var problem = Assert.Single(diagnostics);
        Assert.Equal(BuildingCatalogCodes.UnitUnconfirmed, problem.Code);
        Assert.Equal("cost.amount", problem.Path);
        Assert.Equal("sb1!I4", problem.Cell);

        Assert.All(item.Cost, cost => Assert.Null(cost.Resource));
        Assert.Contains(item.NotesOrEmpty, note =>
            note.Code == BuildingCatalogCodes.UnitUnconfirmed && note.Path == "cost.amount");
    }

    [Fact]
    public void Requirements_ResolveLinksWithoutCycles()
    {
        Assert.True(BuildingCatalog.TryGet("buildings.building.khranilishche-1", out var storage));
        Assert.Equal(
            new[]
            {
                "buildings.building.masterskaya-dukha-1",
                "buildings.building.platinovaya-masterskaya-1"
            },
            storage.Requirements.Select(requirement => requirement.Building));
        Assert.All(storage.Requirements, requirement => Assert.Equal(1, requirement.Level));
        Assert.All(storage.Requirements, requirement =>
            Assert.True(BuildingCatalog.TryGet(requirement.Building, out _)));
        Assert.StartsWith("!!!!Для стройки хранилища", storage.RequirementsText);

        var problems = ValidateRealCatalog();
        Assert.DoesNotContain(problems, problem =>
            problem.Code is BuildingCatalogCodes.RequirementUnresolved
                or BuildingCatalogCodes.RequirementLevelMismatch
                or BuildingCatalogCodes.RequirementCycle);
    }

    [Fact]
    public void Validator_RejectsRequirementCycle()
    {
        var document = BuildingCatalog.Document;
        var items = document.Items!.ToList();
        int index = items.FindIndex(item => item.Id == "buildings.building.masterskaya-dukha-1");

        var broken = new Dictionary<string, string>(items[index].ProvenanceOrEmpty)
        {
            ["requirements"] = "sb1!H4"
        };
        items[index] = items[index] with
        {
            Requirements = new[]
            {
                new BuildingCatalogRequirement("buildings.building.kapishche-2", 2)
            },
            Provenance = broken
        };

        var problems = BuildingCatalogValidator.Validate(
            document with { Items = items },
            RawCatalogText(),
            BuildingCatalog.ReadSourceHashes(typeof(BuildingCatalog).Assembly));

        Assert.Contains(problems, problem => problem.Code == BuildingCatalogCodes.RequirementCycle);
    }

    [Fact]
    public void KapishcheTwo_ReachabilityFromStart_IsNumericalButCurrencyUnconfirmed()
    {
        var plan = BuildingReachability.KapishcheTwo(EstateStartState.NewPlayer);

        Assert.True(plan.RequirementsResolved);
        Assert.True(plan.ResourcesSufficient);
        Assert.False(plan.FullyConfirmed);

        Assert.Equal(100, plan.ConfirmedPlatinumCost);
        Assert.Equal(0, plan.ConfirmedDonationCost);
        Assert.Equal(150, plan.UnconfirmedCostAmount);
        Assert.Equal(250, plan.ProjectedPlatinumCost);
        Assert.Equal(69, plan.TotalBuildSeconds);
        Assert.Equal(18, plan.Steps.Sum(step => step.InstantDonationCost ?? 0));

        Assert.True(plan.ProjectedPlatinumCost <= EstateStartState.NewPlayer.Platinum);
        Assert.True(plan.ConfirmedDonationCost <= EstateStartState.NewPlayer.DonationCoins);
        // Даже если бы стоимость комнат была энергией духа, 150 <= 1000: нехватки нет ни при одной
        // из двух валют, но какая именно валюта — источник не назвал, поэтому FullyConfirmed = false.
        Assert.True(plan.UnconfirmedCostAmount <= EstateStartState.NewPlayer.SpiritEnergy);

        Assert.Equal(
            new[]
            {
                "buildings.building.masterskaya-dukha-1",
                "buildings.building.platinovaya-masterskaya-1",
                "buildings.building.khranilishche-1",
                "buildings.building.kapishche-2"
            },
            plan.Steps.Select(step => step.ItemId));

        Assert.Equal(3, plan.Blockers.Count);
        Assert.All(plan.Blockers, blocker => Assert.Equal(BuildingCatalogCodes.UnitUnconfirmed, blocker.Code));
        Assert.Equal(
            new[] { "sb1!I4", "sb1!J4", "sb1!K4" },
            plan.Blockers.Select(blocker => blocker.Cell));

        Assert.All(plan.Steps.Take(3), step =>
        {
            Assert.Null(step.PlatinumCost);
            Assert.True(step.CostCurrencyUnconfirmed);
            Assert.Equal(1, step.InstantDonationCost);
        });

        var last = plan.Steps.Last();
        Assert.Equal(100, last.PlatinumCost);
        Assert.Null(last.DonationCost);
        Assert.Equal(15, last.InstantDonationCost);
        Assert.Equal(60, last.BuildTime);
        Assert.False(last.CostCurrencyUnconfirmed);
    }

    [BuildingXlsxFact]
    public void WorkbookCells_StillMatchCatalog()
    {
        string path = BuildingMaterials.RequirePath();
        string hashBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        DateTime stampBefore = File.GetLastWriteTimeUtc(path);
        Assert.Equal(WorkbookSha256, hashBefore);

        var cost = LoadSheet(path, CostSheet);
        Assert.Equal(0d, CellNumber(cost, 4, 1));
        Assert.True(CellIsEmpty(cost, 4, 2));
        Assert.True(CellIsEmpty(cost, 4, 3));
        Assert.True(CellIsEmpty(cost, 4, 4));
        Assert.Equal(100d, CellNumber(cost, 5, 1));
        Assert.Equal(15d, CellNumber(cost, 5, 2));
        Assert.Equal(1d, CellNumber(cost, 5, 3));
        Assert.Equal("1 мин", CellText(cost, 5, 4));
        Assert.Equal("Нужно Хранилище 1 ур", CellText(cost, 5, 5));
        Assert.Equal(50d, CellNumber(cost, 4, 8));
        Assert.Equal(50d, CellNumber(cost, 4, 9));
        Assert.Equal(50d, CellNumber(cost, 4, 10));
        Assert.Equal(1d, CellNumber(cost, 4, 12));
        Assert.Equal("3сек", CellText(cost, 4, 13));
        Assert.Equal("3сек", CellText(cost, 4, 14));

        var kapishche = LoadSheet(path, KapishcheSheet);
        Assert.True(CellIsEmpty(kapishche, 4, 1));
        Assert.Equal("Нужно Хранилище 1 ур", CellText(kapishche, 5, 1));
        Assert.True(CellIsEmpty(kapishche, 5, 2));

        Assert.True(BuildingCatalog.TryGetLevel("kapishche", 2, out var step));
        Assert.Equal(Convert.ToInt32(CellNumber(cost, 5, 1)), step.Cost[0].Amount);
        Assert.Equal(Convert.ToInt32(CellNumber(cost, 5, 2)), step.InstantCost!.Amount);
        Assert.Equal(Convert.ToInt32(CellNumber(cost, 5, 3)) * 60, step.BuildTime);
        Assert.Equal(CellText(kapishche, 5, 1), step.RequirementsText);

        Assert.True(BuildingCatalog.TryGetLevel("khranilishche", 1, out var storage));
        Assert.Equal(Convert.ToInt32(CellNumber(cost, 4, 10)), storage.Cost[0].Amount);

        string hashAfter = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        Assert.Equal(hashBefore, hashAfter);
        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(path));
    }

    private static IReadOnlyList<BuildingDiagnostic> ValidateRealCatalog() =>
        BuildingCatalogValidator.Validate(
            BuildingCatalog.Document,
            RawCatalogText(),
            BuildingCatalog.ReadSourceHashes(typeof(BuildingCatalog).Assembly));

    private static string RawCatalogText()
    {
        using var stream = typeof(BuildingCatalog).Assembly
            .GetManifestResourceStream("AncientServer.Content.buildings-catalog.v1.json")
            ?? throw new InvalidOperationException("buildings catalog is not embedded");
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }

    private static DataTable LoadSheet(string path, string sheet)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        using var dataSet = reader.AsDataSet();

        return dataSet.Tables
            .Cast<DataTable>()
            .Single(table => string.Equals(table.TableName, sheet, StringComparison.Ordinal));
    }

    private static DataRow Row(DataTable table, int excelRow) => table.Rows[excelRow - 1];

    private static double CellNumber(DataTable table, int excelRow, int column) =>
        Convert.ToDouble(Row(table, excelRow)[column], CultureInfo.InvariantCulture);

    private static string CellText(DataTable table, int excelRow, int column) =>
        (Convert.ToString(Row(table, excelRow)[column], CultureInfo.InvariantCulture) ?? string.Empty).Trim();

    private static bool CellIsEmpty(DataTable table, int excelRow, int column) =>
        Row(table, excelRow).IsNull(column) || CellText(table, excelRow, column).Length == 0;
}
