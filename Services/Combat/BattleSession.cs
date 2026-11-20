using System.Security.Cryptography;
using System.Text.Json;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services.Combat;

internal sealed record FighterSnapshot(CombatSide Side, int Position, string FighterId, CombatantStats Stats, DamageType? DamageType)
{
    public static FighterSnapshot Of(CombatFighter f) => new(f.Side, f.Position, f.FighterId, f.Stats, f.DamageType);
    public CombatFighter Fighter() => new(Side, Position, FighterId, Stats, DamageType);
}
internal sealed record BattleSnapshot(FighterSnapshot[] Attackers, FighterSnapshot[] Defenders, int WinTestTokens);
internal sealed record BattleView(string Id, string Kind, string TargetId, string SquadId, string ProfileId,
    bool IsTest, bool Active, bool Cancelled, DateTime StartedAtUtc, DateTime ReadyAtUtc, DateTime? FinishedAtUtc,
    CombatResult? Result, int AwardedTestTokens);
internal sealed record BattleReply(string Code, BattleView? Battle = null)
{
    public static BattleReply Error(string code) => new(code);
}

// All transitions take short city -> owner row locks. No transaction is held for battle time.
// Stored snapshots/result survive server restart. All public entry points are Development-only.
internal static class BattleSession
{
    public static async Task<BattleReply> StartAsync(AncientGameContext db, string owner, string kind,
        string targetId, string squadId, string commandId, TimeProvider clock, CancellationToken ct = default)
    {
        if (kind is not ("camp" or "dungeon") || !Valid(targetId) || !Valid(squadId) || !Valid(commandId))
            return BattleReply.Error("INVALID_REQUEST");
        // Replay uses the recorded city even if the player has since moved or the world changed.
        var prior = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.PlayerId == owner && b.CommandId == commandId, ct);
        int? cityId = prior?.CityId ?? (kind == "camp"
            ? await MobAttackLock.FindCityIdByMobAsync(db, targetId)
            : await DungeonCooldown.FindCityIdByDungeonAsync(db, targetId));
        if (cityId is null) return BattleReply.Error("NOT_FOUND");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockCityAsync(db, cityId.Value);
        await GatheringLock.LockPlayerAsync(db, owner);
        var existing = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.PlayerId == owner && b.CommandId == commandId, ct);
        if (existing is not null)
            return existing.Kind == kind && existing.TargetId == targetId && existing.SquadId == squadId
                ? new("OK", View(existing)) : BattleReply.Error("COMMAND_REUSED");
        var player = await db.Players.AsNoTracking().SingleOrDefaultAsync(p => p.Id == owner, ct);
        var city = await db.Cities.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cityId, ct);
        if (player is null || city is null) return BattleReply.Error("NOT_FOUND");
        if (player.CityId != city.Id) return BattleReply.Error("WRONG_CITY");
        if (!await db.Squads.AnyAsync(s => s.Id == squadId && s.PlayerId == owner, ct)) return BattleReply.Error("NOT_FOUND");
        if (await db.Set<Battle>().AnyAsync(b => b.Active && b.PlayerId == owner, ct)) return BattleReply.Error("PLAYER_BUSY");
        var now = clock.GetUtcNow().UtcDateTime;
        if (kind == "camp")
        {
            var camp = city.MobCamps.SingleOrDefault(m => m.Id == targetId);
            if (camp is null) return BattleReply.Error("NOT_FOUND");
            if (!camp.IsAlive && (camp.RespawnTime is null || camp.RespawnTime > now)) return BattleReply.Error("TARGET_UNAVAILABLE");
            if (await db.Set<Battle>().AnyAsync(b => b.Active && b.Kind == "camp" && b.TargetId == targetId, ct))
                return BattleReply.Error("TARGET_BUSY");
        }
        else
        {
            var dungeon = city.Dungeons.SingleOrDefault(d => d.Id == targetId);
            if (dungeon is null) return BattleReply.Error("NOT_FOUND");
            if (player.Level < dungeon.MinPlayerLevel) return BattleReply.Error("LEVEL_REQUIRED");
            var day = DateOnly.FromDateTime(now);
            if (await db.DungeonCompletions.AnyAsync(c => c.PlayerId == owner && c.DungeonId == targetId && c.CompletedOn == day, ct))
                return BattleReply.Error("DAILY_LIMIT");
        }
        var members = await db.SquadMembers.AsNoTracking().Where(m => m.PlayerId == owner && m.SquadId == squadId)
            .OrderBy(m => m.Position).ToListAsync(ct);
        if (members.Count == 0) return BattleReply.Error("EMPTY_SQUAD");
        var attackers = new List<CombatFighter>();
        foreach (var member in members)
        {
            if (await db.Set<EstateOperation>().AnyAsync(x => x.OwnerId == owner && x.Kind == "heal" && x.TargetId == member.PlayerHeroId && x.Status != "claimed", ct))
                return BattleReply.Error("HERO_HEALING");
            var hero = await db.PlayerHeroes.AsNoTracking().SingleOrDefaultAsync(h => h.Id == member.PlayerHeroId && h.PlayerId == owner, ct);
            if (hero is null) return BattleReply.Error("INVALID_HERO");
            var template = HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
            var heroClass = template?.HeroClass switch { "Воитель" => HeroClass.Warrior, "Охотник" => HeroClass.Hunter, "Чародей" => HeroClass.Sorcerer, "Целитель" => HeroClass.Healer, _ => (HeroClass)0 };
            if (template is null || !Enum.IsDefined(heroClass))
                return BattleReply.Error("CONTENT_UNAVAILABLE");
            var full = HeroStatsCalculator.Calculate(heroClass, (HeroRarity)template.Rarity, hero.Level, hero.Stars);
            var health = await db.Set<HeroCombatHealth>().AsNoTracking().SingleOrDefaultAsync(h => h.HeroId == hero.Id, ct);
            decimal hp = health is null ? full.Health : full.Health * (health.Health / health.MaxHealthAtSave);
            if (!HeroHealth.Apply(full, hp).CanFight) return BattleReply.Error("HERO_WOUNDED");
            attackers.Add(new(CombatSide.Attacker, member.Position, hero.Id, CombatantStats.FromHero(full, hp), DevCombatProfile.AttackType(heroClass)));
        }
        var defenders = DevCombatProfile.Defenders();
        var seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(sizeof(ulong)));
        var result = CombatSimulator.Run(attackers, defenders, seed, enableTestStrike: true);
        var battle = new Battle { PlayerId = owner, Kind = kind, TargetId = targetId, CityId = city.Id,
            SquadId = squadId, CommandId = commandId, StartedAtUtc = now,
            ReadyAtUtc = now.AddTicks((long)decimal.Ceiling(result.DurationSeconds * TimeSpan.TicksPerSecond)),
            SnapshotJson = JsonSerializer.Serialize(new BattleSnapshot(attackers.Select(FighterSnapshot.Of).ToArray(), defenders.Select(FighterSnapshot.Of).ToArray(), DevCombatProfile.WinTokens)),
            PlannedResultJson = JsonSerializer.Serialize(result), ProfileId = DevCombatProfile.Id };
        db.Add(battle);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new("OK", View(battle));
    }

    public static async Task<BattleReply> FinishAsync(AncientGameContext db, string owner, string battleId,
        bool cancel, TimeProvider clock, CancellationToken ct = default)
    {
        var hint = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == battleId && b.PlayerId == owner, ct);
        if (hint is null) return BattleReply.Error("NOT_FOUND");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockCityAsync(db, hint.CityId);
        await GatheringLock.LockPlayerAsync(db, owner);
        var battle = await db.Set<Battle>().SingleAsync(b => b.Id == battleId && b.PlayerId == owner, ct);
        if (!battle.Active) return new("OK", View(battle));
        var now = clock.GetUtcNow().UtcDateTime;
        if (!cancel && now < battle.ReadyAtUtc) return BattleReply.Error("NOT_READY");
        // Once finished by server time, a late cancel cannot change the completed outcome.
        bool cancelled = cancel && now < battle.ReadyAtUtc;
        var planned = JsonSerializer.Deserialize<CombatResult>(battle.PlannedResultJson)!;
        var snapshot = JsonSerializer.Deserialize<BattleSnapshot>(battle.SnapshotJson)!;
        var result = cancelled ? CancelAt(snapshot, planned, now - battle.StartedAtUtc) : planned;
        foreach (var fighter in snapshot.Attackers)
        {
            var hp = result.FinalStates.Single(s => s.Side == CombatSide.Attacker && s.FighterId == fighter.FighterId).Health;
            var state = await db.Set<HeroCombatHealth>().SingleOrDefaultAsync(h => h.HeroId == fighter.FighterId, ct);
            if (state is null) { state = new HeroCombatHealth { HeroId = fighter.FighterId }; db.Add(state); }
            state.Health = hp;
            state.MaxHealthAtSave = fighter.Stats.MaxHealth;
            if (hp / fighter.Stats.MaxHealth <= 0.10m)
                db.SquadMembers.RemoveRange(await db.SquadMembers.Where(m => m.PlayerId == owner && m.PlayerHeroId == fighter.FighterId).ToListAsync(ct));
        }
        if (!cancelled && result.Outcome == CombatOutcome.AttackerWin)
        {
            var wallet = await db.Set<CombatTestWallet>().SingleOrDefaultAsync(w => w.PlayerId == owner, ct);
            if (wallet is null) { wallet = new CombatTestWallet { PlayerId = owner }; db.Add(wallet); }
            wallet.Tokens = checked(wallet.Tokens + snapshot.WinTestTokens);
            if (battle.Kind == "camp")
            {
                var city = await db.Cities.SingleAsync(c => c.Id == battle.CityId, ct);
                var camp = city.MobCamps.SingleOrDefault(c => c.Id == battle.TargetId);
                if (camp is not null)
                {
                    camp.IsAlive = false;
                    camp.Health = 0;
                    // Explicit DEV respawn stub; not a proposed final camp rule.
                    camp.RespawnTime = now.AddMinutes(1);
                    db.Entry(city).Property(c => c.MobCamps).IsModified = true;
                }
            }
            else
            {
                // Reserve the date of entry: a battle crossing midnight belongs to its start day.
                db.DungeonCompletions.Add(new DungeonCompletion { PlayerId = owner, DungeonId = battle.TargetId,
                    CompletedOn = DateOnly.FromDateTime(battle.StartedAtUtc), CompletedAtUtc = now });
            }
        }
        battle.Active = false;
        battle.Cancelled = cancelled;
        battle.FinishedAtUtc = now;
        battle.FinalResultJson = JsonSerializer.Serialize(result);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new("OK", View(battle));
    }

    public static async Task<BattleReply> GetAsync(AncientGameContext db, string owner, string id, CancellationToken ct = default)
    {
        var b = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == id && b.PlayerId == owner, ct);
        return b is null ? BattleReply.Error("NOT_FOUND") : new("OK", View(b));
    }
    private static bool Valid(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 64;
    private static BattleView View(Battle b)
    {
        var result = !b.Active && b.FinalResultJson is not null ? JsonSerializer.Deserialize<CombatResult>(b.FinalResultJson) : null;
        return new(b.Id, b.Kind, b.TargetId, b.SquadId, b.ProfileId, true, b.Active, b.Cancelled,
            b.StartedAtUtc, b.ReadyAtUtc, b.FinishedAtUtc, result,
            !b.Active && !b.Cancelled && result?.Outcome == CombatOutcome.AttackerWin ? JsonSerializer.Deserialize<BattleSnapshot>(b.SnapshotJson)!.WinTestTokens : 0);
    }
    private static CombatResult CancelAt(BattleSnapshot snapshot, CombatResult planned, TimeSpan elapsed)
    {
        decimal seconds = Math.Max(0m, elapsed.Ticks / (decimal)TimeSpan.TicksPerSecond);
        // A tick is indivisible: attacks and its dev-effect phase are retained together.
        var events = planned.Events.Where(e => e.TimeSeconds <= seconds).ToArray();
        var states = snapshot.Attackers.Concat(snapshot.Defenders).Select(f => new CombatFinalState(f.Side, f.Position, f.FighterId,
            f.Stats.CurrentHealth - events.Where(e => e.TargetSide == f.Side && e.TargetFighterId == f.FighterId).Sum(e => e.AppliedDamage))).ToArray();
        return new(CombatOutcome.DefenderWin, seconds,
            events.Where(e => e.Side == CombatSide.Attacker).Sum(e => e.AppliedDamage),
            events.Where(e => e.Side == CombatSide.Defender).Sum(e => e.AppliedDamage), states, events, planned.Seed, false);
    }
}
