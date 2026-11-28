using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal enum RosterStatus { Success, InvalidPosition, NotFound, HeroNotFound, HeroAlreadyAssigned, BattleActive, HeroHealing, MarchActive }

internal static class SquadRoster
{
    public const int Capacity = 5;

    // All roster writers serialize on the owner, including changes to different squads.
    public static async Task<RosterStatus> SetAsync(AncientGameContext db, string playerId,
        string squadId, int position, string? heroId, CancellationToken ct = default)
    {
        if (position < 1 || position > Capacity) return RosterStatus.InvalidPosition;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockPlayerAsync(db, playerId);
        if (!await db.Squads.AnyAsync(s => s.Id == squadId && s.PlayerId == playerId, ct))
            return RosterStatus.NotFound;
        if (await db.Set<Battle>().AnyAsync(b => b.PlayerId == playerId && b.SquadId == squadId && b.Active, ct)) return RosterStatus.BattleActive;
        if (await db.Set<March>().AnyAsync(x => x.OwnerId == playerId && x.SquadId == squadId && x.Active, ct)) return RosterStatus.MarchActive;
        if (await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == playerId && db.SquadMembers.Any(m => m.SquadId == squadId && m.PlayerHeroId == x.HeroId), ct)) return RosterStatus.BattleActive;
        var member = await db.SquadMembers.SingleOrDefaultAsync(
            m => m.SquadId == squadId && m.Position == position, ct);
        if (heroId is not null)
        {
            if (!await db.PlayerHeroes.AnyAsync(h => h.Id == heroId && h.PlayerId == playerId, ct))
                return RosterStatus.HeroNotFound;
            if (await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == playerId && x.Kind == "heal" && x.TargetId == heroId && x.Status != "claimed", ct))
                return RosterStatus.HeroHealing;
            if (await db.SquadMembers.AnyAsync(m => m.PlayerHeroId == heroId &&
                (m.SquadId != squadId || m.Position != position), ct))
                return RosterStatus.HeroAlreadyAssigned;
        }
        if (heroId is null)
        {
            if (member is not null) db.SquadMembers.Remove(member);
        }
        else if (member is null)
            db.SquadMembers.Add(new SquadMember { SquadId = squadId, PlayerId = playerId,
                PlayerHeroId = heroId, Position = position });
        else member.PlayerHeroId = heroId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return RosterStatus.Success;
    }
}
