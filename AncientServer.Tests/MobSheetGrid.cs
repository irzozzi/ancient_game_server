using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// Ячейки листа «Аналитика общая» в памяти для <c>MobStatsSheetParser.ParseRows</c>:
/// 8 колонок (A–H), строка 1 — шапка из <c>MobStatsSheetParser.ExpectedHeaders</c>.
/// Нужен, чтобы тесты не открывали XLSX и не зависели от библиотеки чтения книг.
/// </summary>
internal sealed class MobSheetGrid
{
    private const int Columns = 8;
    private const int HeaderRow = 1;

    private readonly Dictionary<(int Row, int Column), string?> _cells = new();
    private int _maxRow = HeaderRow;

    public MobSheetGrid()
        : this(MobStatsSheetParser.ExpectedHeaders.ToArray())
    {
    }

    public MobSheetGrid(IReadOnlyList<string?> headers)
    {
        for (int column = 1; column <= Columns; column++)
            _cells[(HeaderRow, column)] = column <= headers.Count ? headers[column - 1] : null;
    }

    /// <summary>Строка данных: A континент, B территория, C уровень лагеря, D профиль, E–H силы.</summary>
    public MobSheetGrid Row(
        int row,
        string? continent,
        string? territory,
        string? campLevel,
        string? mobProfile,
        string? warrior,
        string? hunter,
        string? sorcerer,
        string? healer)
    {
        Set(1, row, continent)
            .Set(2, row, territory)
            .Set(3, row, campLevel)
            .Set(4, row, mobProfile)
            .Set(5, row, warrior)
            .Set(6, row, hunter)
            .Set(7, row, sorcerer)
            .Set(8, row, healer);
        return this;
    }

    public IReadOnlyList<IReadOnlyList<string?>> Build()
    {
        var rows = new List<IReadOnlyList<string?>>(_maxRow);
        for (int row = 1; row <= _maxRow; row++)
        {
            var values = new string?[Columns];
            for (int column = 1; column <= Columns; column++)
                values[column - 1] = _cells.TryGetValue((row, column), out string? value) ? value : null;
            rows.Add(values);
        }

        return rows;
    }

    private MobSheetGrid Set(int column, int row, string? value)
    {
        _cells[(row, column)] = value;
        if (row > _maxRow)
            _maxRow = row;
        return this;
    }
}
