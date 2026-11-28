using AncientServer.Models;

namespace AncientServer.Services;

public static class WorldGenerator
{
    // Shared topology on every continent. Local city coordinates are combined with the
    // continent origin by journey calculations; numeric IDs remain stable in one seed run.
    public static List<City> GenerateCitiesForContinent(int continentId, ref int nextCityId)
    {
        if (continentId < 1) throw new ArgumentOutOfRangeException(nameof(continentId));
        var cities = new List<City>(120);
        int sourceOrdinal = 0;
        var rings = new[] { (36, 100f, 1), (30, 80f, 2), (24, 60f, 3), (18, 40f, 4), (12, 20f, 5) };
        foreach (var (count, radius, level) in rings)
        for (int index = 0; index < count; index++)
        {
            float angle = 2 * MathF.PI * index / count;
            sourceOrdinal++;
            var source = WorldCityContent.Data.Items.SingleOrDefault(x => x.ContinentId == continentId && x.SourceId == sourceOrdinal);
            var city = new City { Id = nextCityId++, ContinentId = continentId, Level = level,
                CenterX = radius * MathF.Cos(angle), CenterZ = radius * MathF.Sin(angle),
                Name = source?.Name ?? $"Энтелий — город {sourceOrdinal}", Buff = source?.Buff ?? "", ContentId = source?.Id };
            // Bounded placement with guaranteed separation instead of an unbounded retry
            // loop or placing an overlapping object after 500 failed random attempts.
            var points = (from x in Enumerable.Range(0, 10)
                          from z in Enumerable.Range(0, 10)
                          let px = .05f + x * .1f
                          let pz = .05f + z * .1f
                          where Math.Pow(px - .5f, 2) + Math.Pow(pz - .5f, 2) >= .15 * .15
                          select (X: px, Z: pz)).ToArray();
            Random.Shared.Shuffle(points);
            int cursor = 0;
            for (int i = 0; i < 15; i++)
            {
                var point = points[cursor++];
                city.Mines.Add(new Mine { Type = Random.Shared.Next(2) == 0 ? "platinum" : "spirit",
                    LocalX = point.X, LocalZ = point.Z, Amount = 1200, MaxAmount = 1200 });
            }
            for (int i = 0; i < 30; i++)
            {
                var point = points[cursor++];
                city.MobCamps.Add(new MobCamp { MobType = new[] { "goblin", "wolf", "skeleton", "bandit" }[Random.Shared.Next(4)],
                    Level = level, LocalX = point.X, LocalZ = point.Z, Health = 50 + level * 10,
                    MaxHealth = 50 + level * 10, AttackPower = 10 + level * 2,
                    RewardExp = 50 + level * 10, RewardMinPlatinum = 10, RewardMaxPlatinum = 50 });
            }
            for (int i = 0; i < 3; i++)
            {
                var point = points[cursor++];
                city.Dungeons.Add(new Dungeon { DungeonType = new[] { "ancient_temple", "cursed_crypt", "dragon_lair" }[Random.Shared.Next(3)],
                    Level = level, LocalX = point.X, LocalZ = point.Z, LastCompletedTime = DateTime.MinValue,
                    CooldownHours = 24, RewardExp = 200 + level * 100, RewardMinPlatinum = 50 + level * 25,
                    RewardMaxPlatinum = 150 + level * 50, RewardMinSpirit = 30 + level * 15,
                    RewardMaxSpirit = 100 + level * 30, MinPlayerLevel = level * 2 });
            }
            cities.Add(city);
        }
        return cities;
    }
}
