using AncientServer.Services;
namespace AncientServer.Tests;
public sealed class WorldTopologyTests
{
    [Fact]
    public void EveryContinentHasFullTopology_AndNoOverlappingObjects()
    {
        int next = 1;
        for (int continent = 1; continent <= 5; continent++)
        {
            var cities = WorldGenerator.GenerateCitiesForContinent(continent, ref next);
            Assert.Equal(120, cities.Count);
            Assert.All(cities, city =>
            {
                Assert.Equal(continent, city.ContinentId);
                Assert.Equal(15, city.Mines.Count); Assert.Equal(30, city.MobCamps.Count); Assert.Equal(3, city.Dungeons.Count);
                var positions = city.Mines.Select(x => (x.LocalX, x.LocalZ))
                    .Concat(city.MobCamps.Select(x => (x.LocalX, x.LocalZ)))
                    .Concat(city.Dungeons.Select(x => (x.LocalX, x.LocalZ))).ToArray();
                Assert.Equal(48, positions.Distinct().Count());
                Assert.All(positions, p => Assert.True(Math.Pow(p.LocalX - .5, 2) + Math.Pow(p.LocalZ - .5, 2) >= .15 * .15));
            });
        }
        Assert.Equal(601, next);
    }
}
