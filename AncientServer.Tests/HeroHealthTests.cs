using AncientServer.Services;

namespace AncientServer.Tests;

public sealed class HeroHealthTests
{
    [Theory]
    [InlineData("0", false)]
    [InlineData("0.099", false)]
    [InlineData("0.1", false)]
    [InlineData("0.5", true)]
    [InlineData("0.99", true)]
    [InlineData("1", true)]
    public void EveryCombatStat_ScalesFromFullHealth_ExceptMaxHp(string ratioText, bool canFight)
    {
        decimal ratio = decimal.Parse(ratioText, System.Globalization.CultureInfo.InvariantCulture);
        var full = HeroStatsCalculator.Calculate(HeroClass.Warrior, HeroRarity.Gold, 250, 12);
        var effective = HeroHealth.Apply(full, full.Health * ratio);
        Assert.Equal(canFight, effective.CanFight);
        Assert.Equal(full.Health, effective.MaxHealth);
        foreach (var property in typeof(HeroStats).GetProperties().Where(p => p.Name != "Health"))
        {
            decimal before = Convert.ToDecimal(property.GetValue(full));
            decimal after = (decimal)typeof(EffectiveHeroStats).GetProperty(property.Name)!.GetValue(effective)!;
            Assert.Equal(before * ratio, after, precision: 20);
        }
        Assert.Equal(effective, HeroHealth.Apply(full, full.Health * ratio));
    }

    [Fact]
    public void InvalidHealth_IsRejected()
    {
        var stats = HeroStatsCalculator.Calculate(HeroClass.Hunter, HeroRarity.Green, 1, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => HeroHealth.Apply(stats, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeroHealth.Apply(stats, stats.Health + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeroHealth.Apply(default, 0));
    }
}
