using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

// One gate for every server entry point. Central continent unlock is monotonic:
// after four starter continents have a captured level-five city, persist IsAvailable.
internal static class WorldAccess
{
    public static bool CanEnter(Continent continent, int playerLevel) =>
        continent.IsAvailable && playerLevel >= continent.LevelRequirement;

    public static async Task<bool> OpenCentralIfReadyAsync(AncientGameContext db, CancellationToken ct)
    {
        var starters = await db.Continents.Where(x => x.IsStarter && !x.IsCentral).Select(x => x.Id).ToListAsync(ct);
        if (starters.Count < 4) return false;
        var occupied = await db.Cities.Where(x => x.Level == 5 && x.CastleOwnerGuildId != null && x.CastleOwnerGuildId != "")
            .Select(x => x.ContinentId).Distinct().ToListAsync(ct);
        if (!starters.All(occupied.Contains)) return false;
        await db.Continents.Where(x => x.IsCentral && !x.IsAvailable).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsAvailable, true), ct);
        return true;
    }
}
