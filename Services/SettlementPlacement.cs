using AncientServer.Models;

namespace AncientServer.Services;

internal static class SettlementPlacement
{
    // Caller holds the city and continent locks. A placement changes the JSONB city
    // and the player in the same transaction.
    public static bool Place(Player player, City city, Continent continent, DateTime now)
    {
        for (int attempt = 0; attempt < 1000; attempt++)
        {
            float x = Random.Shared.NextSingle(), z = Random.Shared.NextSingle();
            float dx = x - .5f, dz = z - .5f;
            if (dx * dx + dz * dz < .15f * .15f || Occupied(x, z, city)) continue;
            city.Settlements.Add(new() { PlayerId = player.Id, LocalX = x, LocalZ = z, Level = 1 });
            player.CityId = city.Id;
            player.ContinentId = continent.Id;
            player.SettlementLocalX = x;
            player.SettlementLocalZ = z;
            player.SpawnX = player.CurrentX = city.CenterX + dx * 20f;
            player.SpawnZ = player.CurrentZ = city.CenterZ + dz * 20f;
            player.LastLogin = now;
            continent.CurrentPlayers++;
            return true;
        }
        return false;
    }

    private static bool Occupied(float x, float z, City city)
    {
        bool Near(float otherX, float otherZ) => Math.Abs(otherX - x) < .04f && Math.Abs(otherZ - z) < .04f;
        return city.Mines.Any(m => Near(m.LocalX, m.LocalZ)) ||
            city.MobCamps.Any(m => Near(m.LocalX, m.LocalZ)) ||
            city.Dungeons.Any(m => Near(m.LocalX, m.LocalZ)) ||
            city.Settlements.Any(s => Near(s.LocalX, s.LocalZ));
    }
}
