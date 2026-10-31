using System.Globalization;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D04: разбор листа «Города версия 2» без записи в БД. Тесты работают с ячейками
/// в памяти (ParseRows), поэтому не открывают ни XLSX, ни базу данных.
/// </summary>
public class CitySheetParserTests
{
    private const string Sheet = CitySheetParser.SheetName;

    // ---------- Четыре континента и обязательные поля ----------

    [Fact]
    public void ParseRows_FourContinents_ReturnsOneCityPerContinentWithSourceCells()
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск",
                "Восстановление здоровья + 15 охотник")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal(Sheet, result.SheetName);
        Assert.Equal(4, result.Cities.Count);
        Assert.Equal(new[] { 1, 2, 3, 4 }, result.Cities.Select(c => c.ContinentId));
        Assert.Equal(
            new[] { "Триград", "Вихревод", "Топливин", "Радомирск" },
            result.Cities.Select(c => c.Name));
        Assert.Equal(new[] { "U3", "V3", "W3", "X3" }, result.Cities.Select(c => c.NameCell));
        Assert.All(result.Cities, city =>
        {
            Assert.Equal(1, city.SourceId);
            Assert.Equal(1, city.Level);
            Assert.Equal("S3", city.LevelCell);
            Assert.Equal("T3", city.SourceIdCell);
            Assert.Equal("Y3", city.BuffCell);
            Assert.Equal("Восстановление здоровья + 15 охотник", city.Buff);
        });
    }

    [Fact]
    public void ParseRows_AllFiveLevels_AreAccepted()
    {
        var grid = new SheetGrid();
        for (int level = 1; level <= 5; level++)
        {
            grid.Row(
                2 + level,
                $"{level} уровень",
                level.ToString(CultureInfo.InvariantCulture),
                $"Матория-{level}", $"Гранивент-{level}", $"Термалия-{level}", $"Люмания-{level}");
        }

        var result = CitySheetParser.ParseRows(Sheet, grid.Build());

        Assert.True(result.IsValid);
        Assert.Equal(20, result.Cities.Count);
        Assert.Equal(
            new[] { 1, 2, 3, 4, 5 },
            result.Cities.Select(c => c.Level).Distinct().OrderBy(level => level));
    }

    [Theory]
    [InlineData(null, CityImportErrorCodes.LevelMissing)]
    [InlineData("", CityImportErrorCodes.LevelMissing)]
    [InlineData("первый", CityImportErrorCodes.LevelInvalid)]
    [InlineData("1уровень", CityImportErrorCodes.LevelInvalid)]
    [InlineData("6 уровень", CityImportErrorCodes.LevelOutOfRange)]
    [InlineData("10 уровень", CityImportErrorCodes.LevelOutOfRange)]
    public void ParseRows_BadLevel_ReportsLevelCellAndReturnsNoCities(string? level, string expectedCode)
    {
        var rows = new SheetGrid()
            .Row(3, level, "1", "А", "Б", "В", "Г")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal(Sheet, error.Sheet);
        Assert.Equal("S3", error.Cell);
        Assert.Empty(result.Cities);
    }

    [Theory]
    [InlineData(null, CityImportErrorCodes.SourceIdMissing)]
    [InlineData("", CityImportErrorCodes.SourceIdMissing)]
    [InlineData("abc", CityImportErrorCodes.SourceIdInvalid)]
    [InlineData("0", CityImportErrorCodes.SourceIdInvalid)]
    [InlineData("-1", CityImportErrorCodes.SourceIdInvalid)]
    [InlineData("1.5", CityImportErrorCodes.SourceIdInvalid)]
    public void ParseRows_BadSourceId_ReportsSourceIdCellAndReturnsNoCities(
        string? sourceId, string expectedCode)
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", sourceId, "А", "Б", "В", "Г")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedCode, error.Code);
        Assert.Equal("T3", error.Cell);
        Assert.Empty(result.Cities);
    }

    [Fact]
    public void ParseRows_MissingName_ReportsCellAndKeepsOtherContinents()
    {
        var rows = new SheetGrid()
            .Row(3, "2 уровень", "7", "А", null, "В", "Г")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.NameMissing, error.Code);
        Assert.Equal("V3", error.Cell);
        Assert.Contains("континента 2", error.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { 1, 3, 4 }, result.Cities.Select(c => c.ContinentId));
    }

    [Fact]
    public void ParseRows_MissingBuff_ReportsBuffCellAndReturnsNoCities()
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "1", "А", "Б", "В", "Г", null)
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.BuffMissing, error.Code);
        Assert.Equal("Y3", error.Cell);
        Assert.Empty(result.Cities);
    }

    [Fact]
    public void ParseRows_KeepsBuffTextWithDoubleSpace()
    {
        const string buff = "макс здоровье +4%  воитель";
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "1", "А", "Б", "В", "Г", buff)
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.True(result.IsValid);
        Assert.All(result.Cities, city => Assert.Equal(buff, city.Buff));
    }

    // ---------- Дубликаты ----------

    [Fact]
    public void ParseRows_DuplicateName_ReportsSecondCellAndKeepsFirstRecord()
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "1", "Триград", "Вихревод", "Топливин", "Радомирск")
            .Row(4, "1 уровень", "2", "Триград", "Другой", "Третий", "Четвёртый")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.NameDuplicate, error.Code);
        Assert.Equal("U4", error.Cell);
        Assert.Contains("U3", error.Message, StringComparison.Ordinal);
        Assert.Equal(7, result.Cities.Count);
        var first = Assert.Single(result.Cities, city => city.Name == "Триград");
        Assert.Equal("U3", first.NameCell);
    }

    [Fact]
    public void ParseRows_DuplicateSourceId_ReportsSecondCellAndSkipsWholeRow()
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "5", "А", "Б", "В", "Г")
            .Row(4, "1 уровень", "5", "Д", "Е", "Ж", "З")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.SourceIdDuplicate, error.Code);
        Assert.Equal("T4", error.Cell);
        Assert.Equal(4, result.Cities.Count);
        Assert.All(result.Cities, city => Assert.Equal(5, city.SourceId));
    }

    // ---------- Пропуски ----------

    [Theory]
    [InlineData(1, "S4")]
    [InlineData(2, "S4")]
    public void ParseRows_BlankRowsInsideData_ReportsGapAndKeepsBothRows(int blankRows, string expectedCell)
    {
        var grid = new SheetGrid()
            .Row(3, "1 уровень", "1", "А", "Б", "В", "Г")
            .Row(3 + blankRows + 1, "1 уровень", "2", "Д", "Е", "Ж", "З");
        var result = CitySheetParser.ParseRows(Sheet, grid.Build());

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CityImportErrorCodes.RowGap, error.Code);
        Assert.Equal(expectedCell, error.Cell);
        Assert.Equal(8, result.Cities.Count);
    }

    [Fact]
    public void ParseRows_TrailingBlanksAndCenterRow_AreIgnoredWithoutErrors()
    {
        var rows = new SheetGrid()
            .Row(3, "1 уровень", "1", "А", "Б", "В", "Г")
            .Center(6, "Лес ткачих", "Священная Городская стена", "Город Пламени", "Водная пирамида")
            .Build();

        var result = CitySheetParser.ParseRows(Sheet, rows);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal(4, result.Cities.Count);
        Assert.All(result.Cities, city => Assert.Equal(1, city.SourceId));
    }
}



/// <summary>
/// Ячейки листа в памяти: 1-based номера колонок соответствуют Excel (S = 19, T = 20,
/// U–X = 21–24, Y = 25). Строки 1–2 остаются пустыми, как заголовки книги.
/// </summary>
internal sealed class SheetGrid
{
    private const int Columns = 30;
    private const string DefaultBuff = "сила атаки +4% воитель";

    private readonly Dictionary<(int Row, int Column), string?> _cells = new();
    private int _maxRow = 2;

    public SheetGrid Row(
        int row,
        string? level,
        string? sourceId,
        string? matoria,
        string? granivent,
        string? termalia,
        string? lumaria,
        string? buff = DefaultBuff)
    {
        return Set(19, row, level)
            .Set(20, row, sourceId)
            .Set(21, row, matoria)
            .Set(22, row, granivent)
            .Set(23, row, termalia)
            .Set(24, row, lumaria)
            .Set(25, row, buff);
    }

    public SheetGrid Center(int row, string matoria, string granivent, string termalia, string lumaria)
    {
        return Set(19, row, "Центр")
            .Set(21, row, matoria)
            .Set(22, row, granivent)
            .Set(23, row, termalia)
            .Set(24, row, lumaria);
    }

    public IReadOnlyList<IReadOnlyList<string?>> Build()
    {
        var rows = new List<IReadOnlyList<string?>>(_maxRow);
        for (int row = 1; row <= _maxRow; row++)
        {
            var values = new string?[Columns];
            for (int column = 1; column <= Columns; column++)
                values[column - 1] = _cells.TryGetValue((row, column), out var value) ? value : null;
            rows.Add(values);
        }

        return rows;
    }

    private SheetGrid Set(int column, int row, string? value)
    {
        _cells[(row, column)] = value;
        if (row > _maxRow)
            _maxRow = row;
        return this;
    }
}
