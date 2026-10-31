using System.Data;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using AncientServer.Services;
using ExcelDataReader;

namespace AncientServer.Tests;

public sealed class HeroStatsSourceFactAttribute : FactAttribute
{
    public static string? PathToBook => Environment.GetEnvironmentVariable("ANCIENT_HERO_STATS_XLSX") is { Length: > 0 } path
        ? (File.Exists(path) ? path : null)
        : ResolveSibling();
    private static string? ResolveSibling()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i=0; i<7 && d is not null; i++,d=d.Parent)
        {
            string p = Path.GetFullPath(Path.Combine(d.FullName,"..","ancient_game","materials","характеристики new  — 01.07.26.xlsx"));
            if (File.Exists(p)) return p;
        }
        return null;
    }
    public HeroStatsSourceFactAttribute()
    {
        if (PathToBook is null) Skip = "Set ANCIENT_HERO_STATS_XLSX to the original hero stats workbook.";
    }
}

public sealed class HeroStatsCasterTests
{
    [Theory]
    [InlineData(HeroClass.Sorcerer, HeroRarity.Green, 26, 140, 3, 10, 3, "5", "2", "0.3")]
    [InlineData(HeroClass.Sorcerer, HeroRarity.Blue, 35.1, 189, 5, 15, 5, "5", "2", "0.3")]
    [InlineData(HeroClass.Sorcerer, HeroRarity.Purple, 44.2, 238, 8, 20, 10, "3", "5", "0.7")]
    [InlineData(HeroClass.Sorcerer, HeroRarity.Gold, 52, 280, 10, 20, 15, "3", "5", "0.7")]
    [InlineData(HeroClass.Healer, HeroRarity.Green, 24, 157, 13, 13, 1, "7", "2", "0.5")]
    [InlineData(HeroClass.Healer, HeroRarity.Blue, 32.4, 211.95, 13, 15, 5, "7", "2", "0.5")]
    [InlineData(HeroClass.Healer, HeroRarity.Purple, 40.8, 266.9, 13, 17, 5, "7", "2", "0.5")]
    [InlineData(HeroClass.Healer, HeroRarity.Gold, 48, 314, 13, 20, 7, "7", "2", "0.5")]
    public void Level1_ProfilesMatchOwnClass(HeroClass cls, HeroRarity rarity, double attack, double hp,
        int armor, int resist, int regen, string energy, string perHit, string perDamage)
    {
        var s=HeroStatsCalculator.Calculate(cls,rarity,1,1);
        Assert.Equal((decimal)attack,s.Attack); Assert.Equal((decimal)hp,s.Health);
        Assert.Equal(armor,s.Armor); Assert.Equal(resist,s.MagicResist); Assert.Equal(regen,s.HealthRegen);
        Assert.Equal(decimal.Parse(energy,CultureInfo.InvariantCulture),s.EnergyRegen);
        Assert.Equal(decimal.Parse(perHit,CultureInfo.InvariantCulture),s.EnergyPerHit);
        Assert.Equal(decimal.Parse(perDamage,CultureInfo.InvariantCulture),s.EnergyPerDamage);
    }

    [HeroStatsSourceFact]
    public void AllLevelsAndRarities_MatchBook_AndStarRulesMatchSourceFormulas()
    {
        string path=HeroStatsSourceFactAttribute.PathToBook!;
        byte[] original=File.ReadAllBytes(path);
        string hash=Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant();
        Assert.Equal("286a5b5130e336446451da20de28e2b57a5ffa5e2e67edc876e7e1113f8c3dcc",hash);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream=new MemoryStream(original);
        using var reader=ExcelReaderFactory.CreateReader(stream);
        var book=reader.AsDataSet();
        using var zip=new ZipArchive(new MemoryStream(original),ZipArchiveMode.Read);
        foreach(var (cls,sheet,xml) in new[] {
            (HeroClass.Sorcerer,"Чародей (new)","xl/worksheets/sheet5.xml"),
            (HeroClass.Healer,"Целитель (new)","xl/worksheets/sheet6.xml") })
        {
            DataTable table=book.Tables[sheet]!;
            using var xmlStream=zip.GetEntry(xml)!.Open();
            var document=XDocument.Load(xmlStream); XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var formulas=document.Descendants(ns+"c").Where(c=>c.Element(ns+"f") is not null)
                .ToDictionary(c=>(string)c.Attribute("r")!,c=>c.Element(ns+"f")!.Value);
            Assert.Equal("F6+VLOOKUP($F$258,$V:$X,3)*2",formulas["F262"]);
            Assert.Equal("G6+VLOOKUP($F$258,$V:$X,3)*1%",formulas["G262"]);
            Assert.Contains("12*E6+0.24*I6+3*F6",formulas["Q6"]);
            foreach(var (rarity,first) in new[] {(HeroRarity.Green,6),(HeroRarity.Blue,518),(HeroRarity.Purple,774),(HeroRarity.Gold,1030)})
            for(int level=1;level<=250;level++)
            {
                var row=table.Rows[first+level-2];
                var actual=HeroStatsCalculator.Calculate(cls,rarity,level,1);
                var expected=Enumerable.Range(4,13).Select(c=>Convert.ToDecimal(row[c],CultureInfo.InvariantCulture)).ToArray();
                Compare(expected,actual);
                for(int stars=1;stars<=12;stars++)
                {
                    decimal factor=Convert.ToDecimal(table.Rows[stars+2][22],CultureInfo.InvariantCulture); // W4:W15
                    decimal delta=stars==1?0:Convert.ToDecimal(table.Rows[stars+2][23],CultureInfo.InvariantCulture); // X
                    var e=(decimal[])expected.Clone();
                    e[0]*=factor;e[4]*=factor;e[1]+=2*delta;e[2]+=0.01m*delta;e[3]+=0.01m*delta;
                    e[12]=0.32m*(12*e[0]+0.24m*e[4]+3*e[1]+e[5]+e[6]+e[7])*(1+0.0103m*(level-1));
                    Compare(e,HeroStatsCalculator.Calculate(cls,rarity,level,stars));
                }
            }
            if(cls==HeroClass.Healer)
            {
                Assert.Equal(1m,Convert.ToDecimal(table.Rows[5][12]));
                Assert.Equal(3m,Convert.ToDecimal(table.Rows[261][12]));
                // Owner explicitly selected base HPREG=1 despite conflicting star block.
                foreach(int stars in Enumerable.Range(1,12))
                    Assert.Equal(1,HeroStatsCalculator.Calculate(cls,HeroRarity.Green,250,stars).HealthRegen);
            }
        }
        Assert.Equal(hash,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant());
    }
    private static void Compare(decimal[] expected, HeroStats actual)
    {
        decimal[] values={actual.Attack,actual.AttackSpeed,actual.CritChance,actual.CritDamage,
            actual.Health,actual.Armor,actual.MagicResist,actual.Dodge,actual.HealthRegen,
            actual.EnergyRegen,actual.EnergyPerHit,actual.EnergyPerDamage,actual.Power};
        for(int i=0;i<values.Length;i++)
            Assert.True(Math.Abs(values[i]-expected[i])<=Math.Max(1m,Math.Abs(expected[i]))*0.000000000001m,
                $"field={i}, expected={expected[i]}, actual={values[i]}");
    }
    [Theory]
    [InlineData(HeroClass.Sorcerer)]
    [InlineData(HeroClass.Healer)]
    public void FullRange_IsPositive_AndInvalidBoundsAreRejected(HeroClass cls)
    {
        foreach(var rarity in Enum.GetValues<HeroRarity>())
        {
            var full=HeroStatsCalculator.Calculate(cls,rarity,250,12);
            Assert.True(full.Attack>0);Assert.True(full.Health>0);
            Assert.Equal(full.Health,HeroHealth.Apply(full,full.Health*0.5m).MaxHealth);
            Assert.Equal(full.Attack*0.5m,HeroHealth.Apply(full,full.Health*0.5m).Attack);
        }
        Assert.Throws<ArgumentOutOfRangeException>(()=>HeroStatsCalculator.Calculate(cls,HeroRarity.Green,251,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>HeroStatsCalculator.Calculate(cls,HeroRarity.Green,1,13));
    }
}
