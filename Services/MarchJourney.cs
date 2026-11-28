using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

internal sealed record MarchReply(string Code, March? March = null);
internal static class MarchJourney
{
    internal static Task<bool> BusyAsync(AncientGameContext db, string owner, CancellationToken ct = default) =>
        db.Set<March>().AnyAsync(x => x.OwnerId == owner && x.Active, ct);

    public static async Task<MarchReply> StartAsync(AncientGameContext db, string owner, string squad,
        int cityId, string kind, string target, string command, TimeProvider clock, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(squad) || squad.Length > 32 ||
            string.IsNullOrWhiteSpace(command) || command.Length > 64 || target is null || target.Length > 64 ||
            kind is not ("camp" or "dungeon" or "mine" or "city")) return new("INVALID_REQUEST");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockCityAsync(db, cityId);
        await GatheringLock.LockPlayerAsync(db, owner);
        var prior = await db.Set<March>().AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner && x.CommandId == command, ct);
        if (prior is not null) return prior.SquadId == squad && prior.TargetCityId == cityId && prior.Kind == kind && prior.TargetId == target
            ? new("OK", prior) : new("COMMAND_REUSED");
        var player = await db.Players.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner, ct);
        var city = await db.Cities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == cityId, ct);
        if (player is null || city is null || !await db.Squads.AnyAsync(x => x.Id == squad && x.PlayerId == owner, ct)) return new("NOT_FOUND");
        var continent = await db.Continents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == city.ContinentId, ct);
        if (continent is null || !WorldAccess.CanEnter(continent, player.Level)) return new("CONTINENT_LOCKED");
        if (player.CityId <= 0) return new("SETTLEMENT_REQUIRED");
        if (await db.Set<March>().AnyAsync(x => x.SquadId == squad && x.Active, ct) ||
            await db.Set<Battle>().AnyAsync(x => x.PlayerId == owner && x.SquadId == squad && x.Active, ct)) return new("SQUAD_BUSY");
        var members = await db.SquadMembers.Where(x => x.SquadId == squad && x.PlayerId == owner).ToListAsync(ct);
        if (members.Count == 0) return new("EMPTY_SQUAD");
        if (await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == owner && members.Select(m => m.PlayerHeroId).Contains(x.HeroId), ct)) return new("SQUAD_BUSY");
        foreach (var member in members)
        {
            if (await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == owner && x.TargetId == member.PlayerHeroId && x.Kind == "heal" && x.Status != "claimed", ct)) return new("HERO_HEALING");
            var health = await db.Set<HeroCombatHealth>().AsNoTracking().SingleOrDefaultAsync(x => x.HeroId == member.PlayerHeroId, ct);
            if (health is not null && health.Health <= health.MaxHealthAtSave * .1m) return new("HERO_WOUNDED");
        }
        float x = 0, z = 0;
        switch (kind)
        {
            case "camp":
                var camp = city.MobCamps.SingleOrDefault(t => t.Id == target);
                if (camp is null) return new("NOT_FOUND");
                x = camp.LocalX; z = camp.LocalZ; break;
            case "dungeon":
                var dungeon = city.Dungeons.SingleOrDefault(t => t.Id == target);
                if (dungeon is null) return new("NOT_FOUND");
                if (player.Level < dungeon.MinPlayerLevel) return new("LEVEL_REQUIRED");
                x = dungeon.LocalX; z = dungeon.LocalZ; break;
            case "mine":
                var mine = city.Mines.SingleOrDefault(t => t.Id == target);
                if (mine is null) return new("NOT_FOUND");
                x = mine.LocalX; z = mine.LocalZ; break;
            case "city": if (target != city.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) return new("INVALID_REQUEST"); break;
        }
        var origin = await db.Cities.AsNoTracking().SingleOrDefaultAsync(t => t.Id == player.CityId, ct);
        if (origin is null) return new("SETTLEMENT_REQUIRED");
        var originContinent = await db.Continents.AsNoTracking().SingleAsync(t => t.Id == origin.ContinentId, ct);
        double dx = (double)continent.CenterX + city.CenterX + x - originContinent.CenterX - origin.CenterX - player.SettlementLocalX;
        double dz = (double)continent.CenterZ + city.CenterZ + z - originContinent.CenterZ - origin.CenterZ - player.SettlementLocalZ;
        // Explicit provisional speed: ten map units per second, min one second.
        decimal marchSpeed = await EstateCommands.ResearchBonusAsync(db, owner, "march-speed", ct);
        double seconds = Math.Max(1, Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / ((double)CompletionBalance.Data.MarchUnitsPerSecond * (1d + (double)marchSpeed))));
        if (!double.IsFinite(seconds) || seconds > 604800) return new("TARGET_TOO_FAR");
        var now = clock.GetUtcNow().UtcDateTime;
        var march = new March { OwnerId = owner, SquadId = squad, OriginCityId = player.CityId,
            TargetCityId = cityId, Kind = kind, TargetId = target, CommandId = command,
            StartedAtUtc = now, ArrivesAtUtc = now.AddSeconds(seconds), TravelTicks = TimeSpan.FromSeconds(seconds).Ticks };
        march.GatheringSpeedBonus = await EstateCommands.ResearchBonusAsync(db, owner, "gathering-speed", ct);
        db.Add(march); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new("OK", march);
    }

    public static async Task<MarchReply> AdvanceAsync(AncientGameContext db, string owner, string id,
        bool recall, TimeProvider clock, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var hint = await db.Set<March>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner, ct);
        if (hint is null) return new("NOT_FOUND");
        await GatheringLock.LockCityAsync(db, hint.TargetCityId);
        await GatheringLock.LockPlayerAsync(db, owner);
        var march = await db.Set<March>().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner, ct);
        if (march is null) return new("NOT_FOUND");
        var now = clock.GetUtcNow().UtcDateTime;
        if (now < march.StartedAtUtc) now = march.StartedAtUtc;
        if (march.Active && march.Status == "battling") return new("BATTLE_ACTIVE", march);
        if (march.Active && march.Status == "returning" && now >= march.ArrivesAtUtc)
        {
            var player = await db.Players.SingleAsync(x => x.Id == owner, ct);
            if (march.CargoAmount > 0)
            {
                if (march.CargoResource == "platinum")
                {
                    if (player.Platinum > int.MaxValue - march.CargoAmount) return new("BALANCE_LIMIT", march);
                    player.Platinum += march.CargoAmount;
                }
                else if (march.CargoResource == "spirit")
                {
                    if (player.SpiritEnergy > int.MaxValue - march.CargoAmount) return new("BALANCE_LIMIT", march);
                    player.SpiritEnergy += march.CargoAmount;
                }
            }
            march.Active = false; march.Status = "returned"; march.ReturnedAtUtc = march.ArrivesAtUtc;
        }
        else if (march.Active && march.Status == "gathering" && now >= march.ArrivesAtUtc)
        {
            march.Status = "returning"; march.ArrivesAtUtc = march.ArrivesAtUtc.AddTicks(march.TravelTicks);
        }
        else if (march.Active && recall && march.Status == "gathering") return new("GATHERING_ACTIVE", march);
        else if (march.Active && recall && march.Status != "returning")
        {
            var duration = TimeSpan.FromTicks(march.TravelTicks);
            var elapsed = now - march.StartedAtUtc;
            var back = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed < duration ? elapsed : duration;
            march.Status = "returning"; march.ArrivesAtUtc = now.Add(back);
        }
        else if (march.Active && march.Status == "outbound" && now >= march.ArrivesAtUtc)
        {
            march.Status = "arrived";
            if (march.Kind == "mine")
            {
                var city = await db.Cities.SingleAsync(x => x.Id == march.TargetCityId, ct);
                var mine = city.Mines.SingleOrDefault(x => x.Id == march.TargetId);
                if (mine is null || mine.Amount <= 0 || mine.Type is not ("platinum" or "spirit"))
                {
                    march.ResultCode = "TARGET_UNAVAILABLE";
                    march.Status = "returning"; march.ArrivesAtUtc = now.AddTicks(march.TravelTicks);
                }
                else
                {
                    // Temporary carry/rate profile. Reserve finite cargo once under city lock;
                    // it is paid exactly once only after returning home.
                    march.CargoAmount = Math.Min(checked((int)decimal.Ceiling(CompletionBalance.Data.MarchCarry * (1 + await EstateCommands.ResearchBonusAsync(db, owner, "mine-yield", ct)))), mine.Amount);
                    march.CargoResource = mine.Type;
                    mine.Amount -= march.CargoAmount;
                    db.Entry(city).Property(x => x.Mines).IsModified = true;
                    march.Status = "gathering";
                    march.ArrivesAtUtc = march.ArrivesAtUtc.AddSeconds(Math.Ceiling(march.CargoAmount / ((double)CompletionBalance.Data.GatherUnitsPerSecond * (1d + (double)march.GatheringSpeedBonus))));
                    march.ResultCode = "GATHERED";
                }
            }
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new("OK", march);
    }
}
