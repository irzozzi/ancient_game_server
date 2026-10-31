using System.Data;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AncientServer.Services;
using ExcelDataReader;

namespace AncientServer.Tests;

/// <summary>
/// H04: цена повышения уровня героя. Числа сверяются с книгой
/// `стройка_ресурсы_производство_05_июля_26.xlsx`, лист `Рост персонажа и звезд`
/// (строки 4–222 = целевые уровни 2–220).
///
/// Критерий «проверить стоимость»: для каждого целевого уровня 2…100 значения колонок
/// B (осколки) и C (значки) совпадают с ячейками книги, фрагменты (D) равны нулю, а итоги
/// диапазонов совпадают со сводкой G25:L54. Отдельно фиксируется, почему 101+ не выдаётся:
/// там появляются фрагменты, количество которых зависит от редкости героя.
/// </summary>
[Trait("Category", "Content")]
public class HeroLevelUpCostTests
{
    /// <summary>SHA-256 книги из ai-memory/sources.json (подтверждён D11).</summary>
    private const string ExpectedSha256 = "afa58bdde79a6e2dd3ef589bb2aa145313a1cf1a9c2f9d3d60a66d2991c2b37e";

    private const string SheetName = "Рост персонажа и звезд";

    // Индексы колонок листа: A = 0, B = 1, C = 2, D = 3, I = 8.
    private const int LevelColumn = 0;
    private const int ShardsColumn = 1;
    private const int BadgesColumn = 2;
    private const int FragmentsColumn = 3;
    private const int SummaryGreenColumn = 8;

    [Theory]
    [InlineData(2, 1, 1, 1)]
    [InlineData(3, 1, 1, 1)]
    [InlineData(20, 1, 10, 10)]
    [InlineData(21, 2, 4, 11)]
    [InlineData(40, 2, 20, 50)]
    [InlineData(41, 3, 4, 54)]
    [InlineData(60, 3, 20, 139)]
    [InlineData(61, 4, 4, 145)]
    [InlineData(80, 4, 20, 285)]
    [InlineData(81, 5, 4, 294)]
    [InlineData(100, 5, 20, 500)]
    public void TryGet_ReturnsCostFromBookCells(int targetLevel, int tier, int shards, int badges)
    {
        Assert.True(HeroLevelUpCost.TryGet(targetLevel, out HeroLevelCost cost));

        Assert.Equal(targetLevel, cost.TargetLevel);
        Assert.Equal(tier, cost.ShardTier);
        Assert.Equal(shards, cost.Shards);
        Assert.Equal(badges, cost.Badges);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(101)]
    [InlineData(220)]
    [InlineData(250)]
    public void TryGet_RejectsLevelsWithoutConfirmedCost(int targetLevel)
    {
        Assert.False(HeroLevelUpCost.TryGet(targetLevel, out HeroLevelCost cost));
        Assert.Equal(default, cost);
    }

    [Fact]
    public void PricedRange_IsExactlyTwoToHundred()
    {
        Assert.Equal(2, HeroLevelUpCost.MinTargetLevel);
        Assert.Equal(100, HeroLevelUpCost.MaxTargetLevel);

        for (int level = HeroLevelUpCost.MinTargetLevel; level <= HeroLevelUpCost.MaxTargetLevel; level++)
            Assert.True(HeroLevelUpCost.TryGet(level, out _), $"цена уровня {level} должна быть определена");

        Assert.False(HeroLevelUpCost.TryGet(HeroLevelUpCost.MaxTargetLevel + 1, out _));
    }

    [Fact]
    public void ShardTierFor_OutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HeroLevelUpCost.ShardTierFor(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeroLevelUpCost.ShardTierFor(101));
    }

    [HeroXlsxFact]
    public void EveryPricedLevel_MatchesBook_AndFragmentsStartAbove100()
    {
        string path = HeroMaterials.RequirePath();
        byte[] before = File.ReadAllBytes(path);
        DateTime lastWriteBefore = File.GetLastWriteTimeUtc(path);

        string hash = Convert.ToHexString(SHA256.HashData(before)).ToLowerInvariant();
        Assert.Equal(ExpectedSha256, hash);

        DataTable table = LoadSheet(path);

        for (int level = HeroLevelUpCost.MinTargetLevel; level <= HeroLevelUpCost.MaxTargetLevel; level++)
        {
            Assert.True(HeroLevelUpCost.TryGet(level, out HeroLevelCost cost));
            DataRow row = RowOfLevel(table, level);

            Assert.Equal($"{level} уровень", Convert.ToString(row[LevelColumn])?.Trim());
            Assert.Equal(CellInt(row, ShardsColumn), cost.Shards);
            Assert.Equal(CellInt(row, BadgesColumn), cost.Badges);

            // До 100 включительно фрагменты не списываются — иначе цена зависела бы от редкости.
            Assert.Equal(0, CellInt(row, FragmentsColumn));
        }

        // Суммы по диапазонам совпадают с собственной сводкой книги (G25:L54).
        Assert.Equal(CellInt(table.Rows[25], SummaryGreenColumn), SumShards(2, 20));   // I26 = 94
        Assert.Equal(CellInt(table.Rows[26], SummaryGreenColumn), SumBadges(2, 20));   // I27 = 75
        Assert.Equal(CellInt(table.Rows[28], SummaryGreenColumn), SumShards(21, 40));  // I29 = 217
        Assert.Equal(CellInt(table.Rows[29], SummaryGreenColumn), SumBadges(21, 40));  // I30 = 554
        Assert.Equal(CellInt(table.Rows[31], SummaryGreenColumn), SumShards(41, 60));  // I32 = 217
        Assert.Equal(CellInt(table.Rows[32], SummaryGreenColumn), SumBadges(41, 60));  // I33 = 1848
        Assert.Equal(CellInt(table.Rows[34], SummaryGreenColumn), SumShards(61, 80));  // I35 = 217
        Assert.Equal(CellInt(table.Rows[35], SummaryGreenColumn), SumBadges(61, 80));  // I36 = 4209
        Assert.Equal(CellInt(table.Rows[37], SummaryGreenColumn), SumShards(81, 100)); // I38 = 217
        Assert.Equal(CellInt(table.Rows[38], SummaryGreenColumn), SumBadges(81, 100)); // I39 = 7840

        // С уровня 101 фрагменты ненулевые и различаются по редкости героя:
        // 101–150 = 1200/600/300/150, 151–220 = 10880/5440/2715/1348 (I43:L46).
        for (int level = 101; level <= 220; level++)
            Assert.NotEqual("0", Convert.ToString(RowOfLevel(table, level)[FragmentsColumn]));

        Assert.True(CellInt(table.Rows[42], SummaryGreenColumn) > CellInt(table.Rows[42], SummaryGreenColumn + 3));
        Assert.NotEqual(
            CellInt(table.Rows[45], SummaryGreenColumn),
            CellInt(table.Rows[45], SummaryGreenColumn + 3));

        // Книга только читается: байты и время изменения не изменились.
        byte[] after = File.ReadAllBytes(path);
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(after)).ToLowerInvariant());
        Assert.Equal(lastWriteBefore, File.GetLastWriteTimeUtc(path));
    }

    private static DataTable LoadSheet(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        using var dataSet = reader.AsDataSet();

        return dataSet.Tables
            .Cast<DataTable>()
            .Single(table => string.Equals(table.TableName, SheetName, StringComparison.Ordinal));
    }

    /// <summary>Строка книги для целевого уровня: Excel row = уровень + 2, индекс DataTable = уровень + 1.</summary>
    private static DataRow RowOfLevel(DataTable table, int level) => table.Rows[level + 1];

    private static int CellInt(DataRow row, int column) => Convert.ToInt32(row[column]);

    private static int SumShards(int fromLevel, int toLevel) =>
        Enumerable.Range(fromLevel, toLevel - fromLevel + 1)
            .Sum(level => HeroLevelUpCost.TryGet(level, out HeroLevelCost cost) ? cost.Shards : 0);

    private static int SumBadges(int fromLevel, int toLevel) =>
        Enumerable.Range(fromLevel, toLevel - fromLevel + 1)
            .Sum(level => HeroLevelUpCost.TryGet(level, out HeroLevelCost cost) ? cost.Badges : 0);
}
