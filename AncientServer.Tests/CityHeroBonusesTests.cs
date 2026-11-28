using AncientServer.Services;
namespace AncientServer.Tests;
public sealed class CityHeroBonusesTests
{
    private static readonly HeroTemplate Hunter = new("heroes.hero.test", 1, "Test", "Охотник", 1, 1, "человек", 1);
    private static readonly HeroStats Base = HeroStatsCalculator.Calculate(HeroClass.Hunter, HeroRarity.Green, 1, 1);
    [Fact]
    public void BuffsMatchClassOrSpecies_AndUseTheCorrectUnits()
    {
        Assert.Equal(Base.HealthRegen + 15, CityHeroBonuses.Apply(Base, Hunter, "Восстановление здоровья + 15 охотник").HealthRegen);
        Assert.Equal(Base, CityHeroBonuses.Apply(Base, Hunter, "Восстановление здоровья + 15 целитель"));
        Assert.Equal(Base.Attack * 1.04m, CityHeroBonuses.Apply(Base, Hunter, "сила атаки +4% охотник").Attack);
        Assert.Equal(Base.Armor + 5, CityHeroBonuses.Apply(Base, Hunter, "физ броня +5 чел").Armor);
        Assert.Equal(Base.CritChance + .05m, CityHeroBonuses.Apply(Base, Hunter, "Критический шанс + 5% чел").CritChance);
        Assert.Equal(Base, CityHeroBonuses.Apply(Base, Hunter, "Скорость атаки +10 % бог"));
    }
    [Fact]
    public void CityCatalogPreservesDistinctNamesAndHasUniqueStableIds()
    {
        Assert.Equal(480, WorldCityContent.Data.Items.Length);
        Assert.Equal(480, WorldCityContent.Data.Items.Select(x => x.Id).Distinct().Count());
        Assert.Contains(WorldCityContent.Data.Items, x => x.Name == "Стрибоград");
        Assert.Contains(WorldCityContent.Data.Items, x => x.Name == "Стрибоградь");
        Assert.All(HeroContent.Templates, x => Assert.False(string.IsNullOrWhiteSpace(x.Kind)));
    }
}
