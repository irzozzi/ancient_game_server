using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D09: разбор таблицы силы мобов без книги и без БД (`ParseRows`). Ожидаемые значения —
/// ai-memory/MOB-STATS-SPEC.md §10 (примеры M-EX1…M-EX7) и правила §11.
/// </summary>
[Trait("Category", "Content")]
public class MobStatsParserTests
{
    private const string Sheet = MobStatsSheetParser.SheetName;
    private const string FourContinents = "Матория/Гранивент/Термалия/Лумания";
    private const string Green10 = "10 уровень и 1 звезда - зеленый персонаж";

    [Fact]
    public void ParseRows_OneRow_ReturnsFourProfilesWithCellsAndDistinctLevels()
    {
        var rows = new MobSheetGrid()
            .Row(2, FourContinents, "Территория 1", "Уровень 1",
                "1 уровень и 1 звезда - зеленый персонаж",
                "195.4272", "181.28", "165.6384", "160.544")
            .Build();

        var result = MobStatsSheetParser.ParseRows(Sheet, rows);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        Assert.Equal(Sheet, result.SheetName);
        Assert.Equal(4, result.Records.Count);
        Assert.Equal(
            new[] { MobClass.Warrior, MobClass.Hunter, MobClass.Sorcerer, MobClass.Healer },
            result.Records.Select(record => record.MobClass));

        Assert.All(result.Records, record =>
        {
            Assert.Equal(2, record.SourceRow);
            Assert.Equal(FourContinents, record.ContinentGroup);
            Assert.Equal(MobTerritoryKind.Territory, record.TerritoryKind);
            Assert.Equal(1, record.TerritoryLevel);
            Assert.Equal("Территория 1", record.TerritoryLabel);
            Assert.Equal(1, record.CampLevel);
            Assert.Equal(1, record.MobLevel);
            Assert.Equal(1, record.MobStars);
            Assert.Equal(MobRarity.Green, record.MobRarity);
            Assert.Equal("C2", record.CampLevelCell);
            Assert.Equal("D2", record.MobProfileCell);
        });

        // Уровень лагеря, территории и моба — разные поля (M-13).
        var warrior = Assert.Single(result.Records, record => record.MobClass == MobClass.Warrior);
        Assert.Equal(1, warrior.CampLevel);
        Assert.Equal(1, warrior.TerritoryLevel);
        Assert.Equal(1, warrior.MobLevel);
        Assert.Equal(195.4272m, warrior.Strength);
        Assert.Equal("E2", warrior.StrengthCell);

        var healer = Assert.Single(result.Records, record => record.MobClass == MobClass.Healer);
        Assert.Equal(160.544m, healer.Strength);
        Assert.Equal("H2", healer.StrengthCell);
    }

    [Fact]
    public void ParseRows_MergedTerritoryCellsAreForwardFilled_AndTerritoryLevelIsNotCampLevel()
    {
        var grid = new MobSheetGrid();
        grid.Row(2, FourContinents, "Территория 1", "Уровень 1", "1 уровень и 1 звезда - зеленый персонаж",
            "195.4272", "181.28", "165.6384", "160.544");
        // Строки 3–6 книги: A и B пусты, потому что объединены с A2:B2.
        grid.Row(3, null, null, "Уровень 2", "5 уровень и 1 звезда - зеленый персонаж",
            "220.733605084199", "206.486717917745", "187.924381233483", "181.728897946719");
        grid.Row(4, null, null, "Уровень 3", Green10,
            "257.743543900938", "243.522615269116", "220.600017541699", "212.750466771059");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(12, result.Records.Count);
        Assert.All(result.Records, record =>
        {
            Assert.Equal(FourContinents, record.ContinentGroup);
            Assert.Equal("Территория 1", record.TerritoryLabel);
            Assert.Equal(1, record.TerritoryLevel);
        });

        Assert.Equal(new[] { 1, 2, 3 }, result.Records.Select(record => record.CampLevel).Distinct());
        Assert.Equal(new[] { 1, 5, 10 }, result.Records.Select(record => record.MobLevel).Distinct());

        var camp3 = Assert.Single(result.Records, record =>
            record.CampLevel == 3 && record.MobClass == MobClass.Sorcerer);
        Assert.Equal(220.600017541699m, camp3.Strength);
        Assert.Equal("G4", camp3.StrengthCell);
    }

    [Fact]
    public void ParseRows_CenterHasNoTerritoryNumber_AndSameCampOnOtherContinentIsNotDuplicate()
    {
        var grid = new MobSheetGrid();
        grid.Row(2, FourContinents, "Центр", "Уровень 26", "100 уровень и 6 звезда - зеленый персонаж",
            "8618.49618074068", "8819.66677941999", "7705.72734909791", "7271.68870103785");
        grid.Row(3, "Этелий", "Территория 6", "Уровень 26", "100 уровень и 6 звезда - синий персонаж",
            "11578.5730338079", "11863.243260089", "10361.5578323542", "9771.4693118731");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(8, result.Records.Count);

        var center = Assert.Single(result.Records, record =>
            record.TerritoryKind == MobTerritoryKind.Center && record.MobClass == MobClass.Warrior);
        Assert.Null(center.TerritoryLevel);
        Assert.Equal("Центр", center.TerritoryLabel);
        Assert.Equal(26, center.CampLevel);

        var ethelius = Assert.Single(result.Records, record =>
            record.TerritoryKind == MobTerritoryKind.Territory && record.MobClass == MobClass.Warrior);
        Assert.Equal(6, ethelius.TerritoryLevel);
        Assert.Equal(MobRarity.Blue, ethelius.MobRarity);
        Assert.Equal(26, ethelius.CampLevel);

        // Один и тот же лагерь, разные территории — разные числа (§10, M-EX5/M-EX6).
        Assert.NotEqual(center.Strength, ethelius.Strength);
        Assert.Equal(1.3435m, Math.Round(ethelius.Strength / center.Strength, 4));
    }

    // ---------- Шапка и пустой лист ----------

    [Fact]
    public void ParseRows_SwappedHeaderColumns_ReturnsHeaderErrorAndNoRecords()
    {
        var headers = MobStatsSheetParser.ExpectedHeaders.ToArray();
        (headers[4], headers[5]) = (headers[5], headers[4]);
        var grid = new MobSheetGrid(headers)
            .Row(2, FourContinents, "Территория 1", "Уровень 1", Green10, "1", "2", "3", "4");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(MobStatsErrorCodes.HeaderMismatch, error.Code);
        Assert.Equal(string.Empty, error.Cell);
        Assert.Contains("E1", error.Message, StringComparison.Ordinal);
        Assert.Contains("Сила Охотник", error.Message, StringComparison.Ordinal);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void ParseRows_HeaderOnly_ReportsNoDataRows()
    {
        var result = MobStatsSheetParser.ParseRows(Sheet, new MobSheetGrid().Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(MobStatsErrorCodes.NoDataRows, error.Code);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void ParseRows_EmptyRowInsideData_ReportsRowGap()
    {
        var grid = new MobSheetGrid();
        grid.Row(2, FourContinents, "Территория 1", "Уровень 1", Green10, "1", "1", "1", "1");
        grid.Row(4, null, null, "Уровень 2", "5 уровень и 1 звезда - зеленый персонаж", "2", "2", "2", "2");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(MobStatsErrorCodes.RowGap, error.Code);
        Assert.Equal("E3", error.Cell);
        Assert.Equal(8, result.Records.Count);
    }

    // ---------- Континент, территория, лагерь ----------

    [Fact]
    public void ParseRows_ContinentWithLineBreaksAndSlashes_IsNormalized()
    {
        var grid = new MobSheetGrid()
            .Row(2, "Матория/\nГранивент/\nТермалия/\nЛумания /\n", "Территория 1", "Уровень 1", Green10,
                "1", "1", "1", "1");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.All(result.Records, record => Assert.Equal(FourContinents, record.ContinentGroup));
    }

    [Fact]
    public void ParseRows_FirstDataRowWithoutContinentOrTerritory_ReportsMissingValues()
    {
        var noContinent = new MobSheetGrid()
            .Row(2, null, "Территория 1", "Уровень 1", Green10, "1", "1", "1", "1")
            .Build();
        var continentResult = MobStatsSheetParser.ParseRows(Sheet, noContinent);

        Assert.False(continentResult.IsValid);
        Assert.Equal(MobStatsErrorCodes.ContinentMissing, Assert.Single(continentResult.Errors).Code);
        Assert.Empty(continentResult.Records);

        var noTerritory = new MobSheetGrid()
            .Row(2, FourContinents, null, "Уровень 1", Green10, "1", "1", "1", "1")
            .Build();
        var territoryResult = MobStatsSheetParser.ParseRows(Sheet, noTerritory);

        Assert.False(territoryResult.IsValid);
        Assert.Equal(MobStatsErrorCodes.TerritoryMissing, Assert.Single(territoryResult.Errors).Code);
        Assert.Empty(territoryResult.Records);
    }

    [Theory]
    [InlineData("Территория 0", MobStatsErrorCodes.TerritoryOutOfRange)]
    [InlineData("Территория 12", MobStatsErrorCodes.TerritoryOutOfRange)]
    [InlineData("Территория", MobStatsErrorCodes.TerritoryInvalid)]
    [InlineData("территория один", MobStatsErrorCodes.TerritoryInvalid)]
    public void ParseRows_BadTerritory_ReportsTerritoryCell(string territory, string expectedCode)
    {
        var grid = new MobSheetGrid()
            .Row(2, FourContinents, territory, "Уровень 1", Green10, "1", "1", "1", "1");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal("B2", error.Cell);
        Assert.Empty(result.Records);
    }

    [Theory]
    [InlineData(null, MobStatsErrorCodes.CampLevelMissing)]
    [InlineData("", MobStatsErrorCodes.CampLevelMissing)]
    [InlineData("Лагерь 3", MobStatsErrorCodes.CampLevelInvalid)]
    [InlineData("Уровень", MobStatsErrorCodes.CampLevelInvalid)]
    [InlineData("Уровень 56", MobStatsErrorCodes.CampLevelOutOfRange)]
    public void ParseRows_BadCampLevel_ReportsCampCell(string? campLevel, string expectedCode)
    {
        var grid = new MobSheetGrid()
            .Row(2, FourContinents, "Территория 1", campLevel, Green10, "1", "1", "1", "1");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal("C2", error.Cell);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void ParseRows_RepeatedCampInSameTerritory_ReportsDuplicate()
    {
        var grid = new MobSheetGrid();
        grid.Row(2, FourContinents, "Территория 1", "Уровень 1", Green10, "1", "1", "1", "1");
        grid.Row(3, null, null, "Уровень 1", "5 уровень и 1 звезда - зеленый персонаж", "2", "2", "2", "2");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        // Повтор лагеря всегда нарушает и последовательность: в блоке ожидался лагерь 2.
        var duplicate = Assert.Single(
            result.Errors, error => error.Code == MobStatsErrorCodes.CampLevelDuplicate);
        Assert.Equal("C3", duplicate.Cell);
        Assert.Contains("C2", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains(
            result.Errors, error => error.Code == MobStatsErrorCodes.CampLevelSequence);
        // Записи второй строки не добавляются: профиль с этим ключом уже есть.
        Assert.Equal(4, result.Records.Count);
    }

    [Fact]
    public void ParseRows_CampLevelNotConsecutive_ReportsSequenceButKeepsRecords()
    {
        var grid = new MobSheetGrid();
        grid.Row(2, FourContinents, "Территория 1", "Уровень 1", Green10, "1", "1", "1", "1");
        grid.Row(3, null, null, "Уровень 3", "5 уровень и 1 звезда - зеленый персонаж", "2", "2", "2", "2");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        var error = Assert.Single(result.Errors);
        Assert.Equal(MobStatsErrorCodes.CampLevelSequence, error.Code);
        Assert.Equal("C3", error.Cell);
        Assert.Contains("ожидался лагерь 2", error.Message, StringComparison.Ordinal);
        Assert.Equal(8, result.Records.Count);
    }

    // ---------- Профиль моба (колонка D) ----------

    [Theory]
    [InlineData("20 уровень", MobStatsErrorCodes.MobProfileInvalid)]
    [InlineData("20 уровень и 2 звезды - зеленый персонаж", MobStatsErrorCodes.MobProfileInvalid)]
    [InlineData("20 звезд и 2 уровень - зеленый персонаж", MobStatsErrorCodes.MobProfileInvalid)]
    [InlineData("20 уровень и 2 звезда - зеленый герой", MobStatsErrorCodes.MobProfileInvalid)]
    [InlineData("300 уровень и 1 звезда - зеленый персонаж", MobStatsErrorCodes.MobProfileOutOfRange)]
    [InlineData("20 уровень и 13 звезда - зеленый персонаж", MobStatsErrorCodes.MobProfileOutOfRange)]
    public void ParseRows_BadMobProfile_ReportsProfileCell(string profile, string expectedCode)
    {
        var grid = new MobSheetGrid()
            .Row(2, FourContinents, "Территория 1", "Уровень 1", profile, "1", "1", "1", "1");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal("D2", error.Cell);
        Assert.Empty(result.Records);
    }

    [Theory]
    [InlineData("20 уровень и 2 звезда - зеленый персонаж", MobRarity.Green)]
    [InlineData("20 уровень и 2 звезда - синий персонаж", MobRarity.Blue)]
    [InlineData("20 уровень и 2 звезда - фиолетовый персонаж", MobRarity.Purple)]
    [InlineData("20 уровень и 2 звезда - золотой персонаж", MobRarity.Gold)]
    public void ParseRows_RarityIsReadFromProfileLabel(string profile, MobRarity expected)
    {
        var grid = new MobSheetGrid()
            .Row(2, FourContinents, "Территория 1", "Уровень 1", profile, "1", "1", "1", "1");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(20, result.Records[0].MobLevel);
        Assert.Equal(2, result.Records[0].MobStars);
        Assert.All(result.Records, record => Assert.Equal(expected, record.MobRarity));
    }

    // ---------- Сила (колонки E–H) ----------

    [Theory]
    [InlineData(null, MobStatsErrorCodes.StrengthMissing)]
    [InlineData("", MobStatsErrorCodes.StrengthMissing)]
    [InlineData("abc", MobStatsErrorCodes.StrengthInvalid)]
    [InlineData("0", MobStatsErrorCodes.StrengthInvalid)]
    [InlineData("-5", MobStatsErrorCodes.StrengthInvalid)]
    public void ParseRows_BadStrength_ReportsStrengthCellAndNoRecords(string? strength, string expectedCode)
    {
        var grid = new MobSheetGrid()
            .Row(2, FourContinents, "Территория 1", "Уровень 1", Green10, "1", "2", strength, "4");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal("G2", error.Cell);
        // Без всех четырёх сил строка не даёт записей (M-08).
        Assert.Empty(result.Records);
    }

    [Fact]
    public void ParseRows_LargeStrength_IsKeptWithoutRounding()
    {
        var grid = new MobSheetGrid()
            .Row(2, "Этелий", "Территория 11", "Уровень 55", "220 уровень и 11 звезда - синий персонаж",
                "1074879.51475504", "1104914.17403031", "963158.718837029", "907656.631685698");

        var result = MobStatsSheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        var warrior = Assert.Single(result.Records, record => record.MobClass == MobClass.Warrior);
        Assert.Equal(1074879.51475504m, warrior.Strength);
        Assert.Equal(220, warrior.MobLevel);
        Assert.Equal(11, warrior.MobStars);
        Assert.Equal(55, warrior.CampLevel);
        Assert.Equal(11, warrior.TerritoryLevel);
        Assert.Equal(MobRarity.Blue, warrior.MobRarity);
        Assert.Equal("E2", warrior.StrengthCell);
    }
}
