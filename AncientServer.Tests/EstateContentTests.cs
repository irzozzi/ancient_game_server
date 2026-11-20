using AncientServer.Services;

namespace AncientServer.Tests;

public class EstateContentTests
{
    [Fact]
    public void RealWorkbookFields_AndProvisionalBalanceRemainDistinct()
    {
        Assert.Equal(314, EstateContent.Data.Buildings.Length);
        var build = Assert.Single(EstateContent.Data.Buildings, x => x.Kind == "kapishche" && x.Level == 7);
        Assert.Contains(build.Requirements, x => x.Kind == "hospital" && x.Level == 6);
        Assert.Contains(build.Requirements, x => x.Kind == "storage" && x.Level == 6);
        var workshop = Assert.Single(EstateContent.Data.Buildings, x => x.Kind == "platinum-workshop" && x.Level == 1);
        Assert.Equal((50, 3, true), (workshop.Platinum, workshop.Seconds, workshop.ProvisionalCurrency));
        Assert.Equal((500m, 2000, 3, 0m), (EstateContent.Level(1).ProductionPerHour, EstateContent.Level(1).Storage,
            EstateContent.Level(1).HospitalSlots, EstateContent.Level(1).HealSpeed));
        var recipe = Assert.Single(EstateContent.Data.Shards, x => x.Level == 1);
        Assert.Equal((2, 800, 120), (recipe.Amount, recipe.Spirit, recipe.Seconds));
        Assert.All(EstateContent.Data.Research, node => Assert.Equal(new[] { 200, 400, 600, 800, 1000 }, node.PointsPerLevel));
        Assert.Equal("estate-provisional.v1", EstateContent.Provisional.Version);
    }
}
