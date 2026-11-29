using System.Text.Json;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services.Combat;

internal sealed record TimelineFighter(CombatSide Side, int Position, string FighterId, string Name,
    string? TemplateId, decimal Health, decimal MaxHealth, int Wave, string? HeroClass);
internal sealed record BattleTimeline(string Id, DateTime ServerTimeUtc, decimal ElapsedSeconds, decimal DurationSeconds,
    bool Complete, int Cursor, IReadOnlyList<TimelineFighter> Fighters, IReadOnlyList<CombatEvent> Events);
internal sealed record TimelineReply(string Code, BattleTimeline? Data = null);

internal static class BattleTimelineReader
{
    public static async Task<TimelineReply> ReadAsync(AncientGameContext db, string owner, string id, int cursor,
        TimeProvider clock, CancellationToken ct = default)
    {
        if (cursor < 0 || cursor > CombatSimulator.MaxEvents) return new("INVALID_REQUEST");
        var battle = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id &&
            (x.PlayerId == owner || x.DefendingPlayerId == owner), ct);
        if (battle is null) return new("NOT_FOUND");
        var snapshot = JsonSerializer.Deserialize<BattleSnapshot>(battle.SnapshotJson)!;
        var result = JsonSerializer.Deserialize<CombatResult>(battle.FinalResultJson ?? battle.PlannedResultJson)!;
        var now = clock.GetUtcNow().UtcDateTime;
        var elapsed = battle.Active ? Math.Clamp((now - battle.StartedAtUtc).Ticks / (decimal)TimeSpan.TicksPerSecond, 0, result.DurationSeconds) : result.DurationSeconds;
        var due = result.Events.TakeWhile(x => x.TimeSeconds <= elapsed).ToArray();
        int start = Math.Min(cursor, due.Length);
        var fighters = snapshot.Attackers.Concat(snapshot.Defenders).ToArray();
        var ids = fighters.Where(x => x.OwnerId is not null).Select(x => x.FighterId).ToArray();
        var heroes = await db.PlayerHeroes.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var views = fighters.Select(f =>
        {
            var hero = heroes.SingleOrDefault(x => x.Id == f.FighterId);
            var template = hero is null ? null : HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
            var heroClass = template?.HeroClass;
            if (f.OwnerId is null && battle.Kind == "campaign")
                heroClass = CampaignCombatProfile.ClassName(f.FighterId, f.Position);
            return new TimelineFighter(f.Side, f.Position, f.FighterId, template?.Name ?? $"{heroClass ?? "Страж"} {f.Position}", template?.Id,
                f.Stats.CurrentHealth, f.Stats.MaxHealth, f.Wave, heroClass);
        }).ToArray();
        // Deliberately exclude seed, future events, planned outcome and final states.
        return new("OK", new(battle.Id, now, elapsed, result.DurationSeconds, !battle.Active, due.Length, views, due.Skip(start).ToArray()));
    }
}
