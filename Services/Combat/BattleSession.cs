using System.Security.Cryptography;
using System.Text.Json;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services.Combat;

internal sealed record FighterSnapshot(CombatSide Side, int Position, string FighterId, CombatantStats Stats, DamageType? DamageType, string? OwnerId = null, int Wave = 1)
{
    public static FighterSnapshot Of(CombatFighter f) => new(f.Side, f.Position, f.FighterId, f.Stats, f.DamageType);
    public CombatFighter Fighter() => new(Side, Position, FighterId, Stats, DamageType);
}
internal sealed record BattleSnapshot(FighterSnapshot[] Attackers, FighterSnapshot[] Defenders, int WinTestTokens, int Platinum = 0, int Spirit = 0, int Experience = 0, string? CaptureGuildId = null, int Badges = 0);
internal sealed record BattleReward(int Platinum, int Spirit, int Experience, int Badges);
internal sealed record BattleView(string Id, string Kind, string TargetId, string SquadId, string ProfileId,
    bool IsTest, bool Active, bool Cancelled, DateTime StartedAtUtc, DateTime ReadyAtUtc, DateTime? FinishedAtUtc,
    CombatResult? Result, int AwardedTestTokens, BattleReward? Reward = null);
internal sealed record BattleReply(string Code, BattleView? Battle = null)
{
    public static BattleReply Error(string code) => new(code);
}

// All transitions take short city -> owner row locks. No transaction is held for battle time.
// Stored snapshots/results survive restart. Direct legacy starts use the development profile;
// production battles are entered through server-owned marches.
internal static class BattleSession
{
    public static async Task<BattleReply> StartAsync(AncientGameContext db, string owner, string kind,
        string targetId, string squadId, string commandId, TimeProvider clock, CancellationToken ct = default, string? marchId = null, bool worldProfile = false)
    {
        if (kind is not ("camp" or "dungeon" or "city" or "campaign") || !Valid(targetId) || !Valid(squadId) || !Valid(commandId))
            return BattleReply.Error("INVALID_REQUEST");
        int stageIndex = kind == "campaign" ? Array.FindIndex(AdventureContent.Data.Stages, x => x.Id == targetId) : -1;
        var stage = stageIndex < 0 ? null : AdventureContent.Data.Stages[stageIndex];
        if (kind == "campaign" && stage is null) return BattleReply.Error("NOT_FOUND");
        worldProfile |= stage is not null;
        // Replay uses the recorded city even if the player has since moved or the world changed.
        var prior = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.PlayerId == owner && b.CommandId == commandId, ct);
        int? cityId = prior?.CityId ?? (kind == "city" ? (int.TryParse(targetId, out var captureCityId) ? captureCityId : null) : kind == "camp"
            ? await MobAttackLock.FindCityIdByMobAsync(db, targetId)
            : kind == "campaign"
                ? await db.Players.AsNoTracking().Where(x => x.Id == owner).Select(x => (int?)x.CityId).SingleOrDefaultAsync(ct)
                : await DungeonCooldown.FindCityIdByDungeonAsync(db, targetId));
        if (cityId is null or <= 0) return BattleReply.Error("NOT_FOUND");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await GatheringLock.LockCityAsync(db, cityId.Value);
        var garrisonHint = kind == "city" ? await db.Set<CityGarrison>().AsNoTracking().SingleOrDefaultAsync(x => x.CityId == cityId, ct) : null;
        foreach (var actor in new[] { owner, garrisonHint?.OwnerId }.Where(x => x is not null).Select(x => x!).Distinct().OrderBy(x => x, StringComparer.Ordinal))
            await GatheringLock.LockPlayerAsync(db, actor);
        var existing = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.PlayerId == owner && b.CommandId == commandId, ct);
        if (existing is not null)
            return existing.Kind == kind && existing.TargetId == targetId && existing.SquadId == squadId
                ? new("OK", View(existing)) : BattleReply.Error("COMMAND_REUSED");
        var player = await db.Players.AsNoTracking().SingleOrDefaultAsync(p => p.Id == owner, ct);
        var city = await db.Cities.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cityId, ct);
        if (player is null || city is null) return BattleReply.Error("NOT_FOUND");
        March? march = null;
        if (marchId is not null)
        {
            march = await db.Set<March>().SingleOrDefaultAsync(x => x.Id == marchId && x.OwnerId == owner, ct);
            if (march is null || !march.Active || march.Kind != kind || march.TargetId != targetId || march.SquadId != squadId ||
                march.TargetCityId != city.Id) return BattleReply.Error("INVALID_MARCH");
            if (march.Status is not ("outbound" or "arrived") || clock.GetUtcNow().UtcDateTime < march.ArrivesAtUtc)
                return BattleReply.Error("NOT_ARRIVED");
        }
        else if (player.CityId != city.Id) return BattleReply.Error("WRONG_CITY");
        if (await db.Set<March>().AnyAsync(x => x.OwnerId == owner && x.SquadId == squadId && x.Active && x.Id != marchId, ct))
            return BattleReply.Error("PLAYER_BUSY");
        if (!await db.Squads.AnyAsync(s => s.Id == squadId && s.PlayerId == owner, ct)) return BattleReply.Error("NOT_FOUND");
        if (await db.Set<Battle>().AnyAsync(b => b.Active && b.PlayerId == owner && b.SquadId == squadId, ct)) return BattleReply.Error("PLAYER_BUSY");
        bool firstClear = false;
        if (stage is not null)
        {
            var stages = db.Set<CampaignClear>().AsNoTracking().Where(x => x.PlayerId == owner);
            if (stageIndex > 0 && !await stages.AnyAsync(x => x.StageId == AdventureContent.Data.Stages[stageIndex - 1].Id, ct))
                return BattleReply.Error("STAGE_LOCKED");
            if (await db.Set<Battle>().AnyAsync(b => b.Active && b.PlayerId == owner && b.Kind == "campaign", ct))
                return BattleReply.Error("CAMPAIGN_ACTIVE");
            firstClear = !await stages.AnyAsync(x => x.StageId == targetId, ct);
        }
        var now = clock.GetUtcNow().UtcDateTime;
        var continent = await db.Continents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == city.ContinentId, ct);
        if (continent is null || !WorldAccess.CanEnter(continent, player.Level)) return BattleReply.Error("CONTINENT_LOCKED");
        string? captureGuildId = null;
        if (kind == "city")
        {
            if (march is null) return BattleReply.Error("MARCH_REQUIRED");
            var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
            if (membership is null) return BattleReply.Error("MEMBERSHIP_REQUIRED");
            if (membership.Role is not ("leader" or "officer")) return BattleReply.Error("FORBIDDEN");
            if (city.CastleOwnerGuildId == membership.GuildId) return BattleReply.Error("ALREADY_OWNED");
            if (await db.Set<Battle>().AnyAsync(x => x.CityId == city.Id && x.Kind == "city" && x.Active, ct)) return BattleReply.Error("TARGET_BUSY");
            captureGuildId = membership.GuildId;
        }
        else if (kind == "camp")
        {
            var camp = city.MobCamps.SingleOrDefault(m => m.Id == targetId);
            if (camp is null) return BattleReply.Error("NOT_FOUND");
            if (!camp.IsAlive && (camp.RespawnTime is null || camp.RespawnTime > now)) return BattleReply.Error("TARGET_UNAVAILABLE");
            if (await db.Set<Battle>().AnyAsync(b => b.Active && b.Kind == "camp" && b.TargetId == targetId, ct))
                return BattleReply.Error("TARGET_BUSY");
        }
        else if (kind == "dungeon")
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
        if (await db.Set<BattleReservation>().AnyAsync(x => x.OwnerId == owner && members.Select(m => m.PlayerHeroId).Contains(x.HeroId), ct)) return BattleReply.Error("PLAYER_BUSY");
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
            if (worldProfile || marchId is not null)
            {
                var home = await db.Cities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == player.CityId, ct);
                full = await HeroEquipmentBonuses.ApplyAsync(db, owner, hero.Id, full, ct);
                full = CityHeroBonuses.Apply(full, template, home?.Buff);
                if (kind is "camp" or "dungeon")
                {
                    var energyBonus = await EstateCommands.ResearchBonusAsync(db, owner, kind == "camp" ? "camp-energy-rate" : "dungeon-energy-rate", ct);
                    full = full with { EnergyRegen = full.EnergyRegen * (1 + energyBonus) };
                }
            }
            var health = await db.Set<HeroCombatHealth>().AsNoTracking().SingleOrDefaultAsync(h => h.HeroId == hero.Id, ct);
            decimal hp = health is null ? full.Health : full.Health * (health.Health / health.MaxHealthAtSave);
            if (!HeroHealth.Apply(full, hp).CanFight) return BattleReply.Error("HERO_WOUNDED");
            attackers.Add(new(CombatSide.Attacker, member.Position, hero.Id, CombatantStats.FromHero(full, hp), DevCombatProfile.AttackType(heroClass)));
        }
        worldProfile |= marchId is not null;
        int targetLevel = kind switch
        {
            "camp" => city.MobCamps.Single(x => x.Id == targetId).Level,
            "dungeon" => city.Dungeons.Single(x => x.Id == targetId).Level,
            _ => city.Level
        };
        var defenders = stage is not null ? CampaignCombatProfile.Defenders(stage)
            : worldProfile ? WorldCombatProfile.Defenders(targetLevel, kind is "dungeon" or "city") : DevCombatProfile.Defenders();
        var defendingWaves = new List<CombatFighter[]> { defenders };
        string? defendingOwner = null;
        if (kind == "city" && garrisonHint is not null)
        {
            var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == garrisonHint.OwnerId, ct);
            if (membership is not null && membership.GuildId == city.CastleOwnerGuildId)
            {
                var selectedSquads = new[] { garrisonHint.SquadId }.Concat(JsonSerializer.Deserialize<string[]>(garrisonHint.AdditionalSquadIdsJson) ?? Array.Empty<string>()).Take(5).ToArray();
                var eligibleWaves = new List<CombatFighter[]>();
                foreach (var selectedSquad in selectedSquads)
                {
                if (await db.Set<March>().AnyAsync(x => x.SquadId == selectedSquad && x.Active, ct)) continue;
                var defence = new List<CombatFighter>();
                var guards = await db.SquadMembers.AsNoTracking().Where(x => x.SquadId == selectedSquad && x.PlayerId == garrisonHint.OwnerId).OrderBy(x => x.Position).ToListAsync(ct);
                foreach (var guard in guards)
                {
                    if (await db.Set<BattleReservation>().AnyAsync(x => x.HeroId == guard.PlayerHeroId, ct)) continue;
                    if (await db.Set<EstateOperation>().AnyAsync(x => x.TargetId == guard.PlayerHeroId && x.Kind == "heal" && x.Status != "claimed", ct)) continue;
                    var hero = await db.PlayerHeroes.AsNoTracking().SingleAsync(x => x.Id == guard.PlayerHeroId, ct);
                    var template = HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
                    var cls = template?.HeroClass switch { "Воитель" => HeroClass.Warrior, "Охотник" => HeroClass.Hunter,
                        "Чародей" => HeroClass.Sorcerer, "Целитель" => HeroClass.Healer, _ => (HeroClass)0 };
                    if (template is null || !Enum.IsDefined(cls)) continue;
                    var full = HeroStatsCalculator.Calculate(cls, (HeroRarity)template.Rarity, hero.Level, hero.Stars);
                    var defender = await db.Players.AsNoTracking().SingleAsync(x => x.Id == garrisonHint.OwnerId, ct);
                    var home = await db.Cities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == defender.CityId, ct);
                    full = await HeroEquipmentBonuses.ApplyAsync(db, garrisonHint.OwnerId, hero.Id, full, ct);
                    full = CityHeroBonuses.Apply(full, template, home?.Buff);
                    var garrisonLevel = await (from room in db.Rooms.AsNoTracking()
                        join estate in db.Estates.AsNoTracking() on room.EstateId equals estate.Id
                        where estate.OwnerId == garrisonHint.OwnerId && room.Kind == "garrison"
                        select room.Level).FirstOrDefaultAsync(ct);
                    if (garrisonLevel > 0)
                    {
                        var bonus = EstateExtraContent.Level(garrisonLevel);
                        var researchAttack = await EstateCommands.ResearchBonusAsync(db, garrisonHint.OwnerId, "garrison-attack", ct);
                        var researchDefence = await EstateCommands.ResearchBonusAsync(db, garrisonHint.OwnerId, "garrison-defense", ct);
                        full = full with { Attack = full.Attack * (1 + bonus.GarrisonAttack + researchAttack), Health = full.Health * (1 + bonus.GarrisonHealth),
                            Armor = checked((int)decimal.Ceiling(full.Armor * (1 + researchDefence))), MagicResist = checked((int)decimal.Ceiling(full.MagicResist * (1 + researchDefence))) };
                    }
                    var health = await db.Set<HeroCombatHealth>().AsNoTracking().SingleOrDefaultAsync(x => x.HeroId == hero.Id, ct);
                    decimal hp = health is null ? full.Health : full.Health * health.Health / health.MaxHealthAtSave;
                    if (!HeroHealth.Apply(full, hp).CanFight) continue;
                    defence.Add(new(CombatSide.Defender, guard.Position, hero.Id, CombatantStats.FromHero(full, hp), DevCombatProfile.AttackType(cls)));
                }
                if (defence.Count > 0) eligibleWaves.Add(defence.ToArray());
                }
                if (eligibleWaves.Count > 0)
                { defendingWaves = eligibleWaves; defenders = eligibleWaves.SelectMany(x => x).ToArray(); defendingOwner = garrisonHint.OwnerId; }
            }
        }
        var seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(sizeof(ulong)));
        var rewardRandom = new CombatRandom(seed ^ 0x7A8B991011UL);
        int platinum = 0, spirit = 0, experience = 0, badges = 0;
        if (stage is not null && firstClear)
            (platinum, spirit, badges) = (stage.Platinum, stage.Spirit, stage.Badges);
        else if (worldProfile && kind is "camp" or "dungeon")
        {
            if (kind == "camp")
            {
                var target = city.MobCamps.Single(x => x.Id == targetId);
                if (target.RewardMinPlatinum < 0 || target.RewardMaxPlatinum < target.RewardMinPlatinum || target.RewardExp < 0) return BattleReply.Error("CONTENT_UNAVAILABLE");
                platinum = RollReward(target.RewardMinPlatinum, target.RewardMaxPlatinum, rewardRandom); experience = target.RewardExp;
            }
            else
            {
                var target = city.Dungeons.Single(x => x.Id == targetId);
                if (target.RewardMinPlatinum < 0 || target.RewardMaxPlatinum < target.RewardMinPlatinum || target.RewardMinSpirit < 0 || target.RewardMaxSpirit < target.RewardMinSpirit || target.RewardExp < 0) return BattleReply.Error("CONTENT_UNAVAILABLE");
                platinum = RollReward(target.RewardMinPlatinum, target.RewardMaxPlatinum, rewardRandom);
                spirit = RollReward(target.RewardMinSpirit, target.RewardMaxSpirit, rewardRandom); experience = target.RewardExp;
            }
        }

        var result = defendingWaves.Count == 1
            ? CombatSimulator.Run(attackers, defenders, seed, enableTestStrike: !worldProfile, enableHealthRegen: worldProfile, enableSkills: worldProfile)
            : CombatWaves.Run(attackers, defendingWaves, seed, worldProfile);
        var battle = new Battle { PlayerId = owner, DefendingPlayerId = defendingOwner, Kind = kind, TargetId = targetId, CityId = city.Id,
            SquadId = squadId, CommandId = commandId, StartedAtUtc = now,
            ReadyAtUtc = now.AddTicks((long)decimal.Ceiling(result.DurationSeconds * TimeSpan.TicksPerSecond)),
            SnapshotJson = JsonSerializer.Serialize(new BattleSnapshot(attackers.Select(x => FighterSnapshot.Of(x) with { OwnerId = owner }).ToArray(), defendingWaves.SelectMany((wave, index) => wave.Select(x => FighterSnapshot.Of(x) with { OwnerId = defendingOwner, Wave = index + 1 })).ToArray(), worldProfile ? 0 : DevCombatProfile.WinTokens, platinum, spirit, experience, captureGuildId, badges)),
            PlannedResultJson = JsonSerializer.Serialize(result),
            ProfileId = stage is not null ? CampaignCombatProfile.Id : worldProfile ? WorldCombatProfile.Id : DevCombatProfile.Id };
        if (march is not null) { march.Status = "battling"; march.BattleId = battle.Id; }
        db.Add(battle);
        foreach (var hero in attackers) db.Add(new BattleReservation { HeroId = hero.FighterId, OwnerId = owner, BattleId = battle.Id });
        if (defendingOwner is not null)
            foreach (var hero in defenders) db.Add(new BattleReservation { HeroId = hero.FighterId, OwnerId = defendingOwner, BattleId = battle.Id });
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
        var participants = await db.Set<BattleReservation>().AsNoTracking().Where(x => x.BattleId == battleId).Select(x => x.OwnerId).ToListAsync(ct);
        foreach (var actor in participants.Append(owner).Distinct().OrderBy(x => x, StringComparer.Ordinal))
            await GatheringLock.LockPlayerAsync(db, actor);
        var battle = await db.Set<Battle>().SingleAsync(b => b.Id == battleId && b.PlayerId == owner, ct);
        if (!battle.Active) return new("OK", View(battle));
        var now = clock.GetUtcNow().UtcDateTime;
        if (!cancel && now < battle.ReadyAtUtc) return BattleReply.Error("NOT_READY");
        // Once finished by server time, a late cancel cannot change the completed outcome.
        bool cancelled = cancel && now < battle.ReadyAtUtc;
        var planned = JsonSerializer.Deserialize<CombatResult>(battle.PlannedResultJson)!;
        var snapshot = JsonSerializer.Deserialize<BattleSnapshot>(battle.SnapshotJson)!;
        var result = cancelled ? CancelAt(snapshot, planned, now - battle.StartedAtUtc) : planned;
        foreach (var fighter in snapshot.Attackers.Concat(snapshot.Defenders.Where(x => x.OwnerId is not null)))
        {
            var fighterOwner = fighter.OwnerId ?? owner;
            var hp = result.FinalStates.Single(s => s.Side == fighter.Side && s.FighterId == fighter.FighterId).Health;
            var state = await db.Set<HeroCombatHealth>().SingleOrDefaultAsync(h => h.HeroId == fighter.FighterId, ct);
            if (state is null) { state = new HeroCombatHealth { HeroId = fighter.FighterId }; db.Add(state); }
            state.Health = hp;
            state.MaxHealthAtSave = fighter.Stats.MaxHealth;
            if (hp / fighter.Stats.MaxHealth <= 0.10m)
                db.SquadMembers.RemoveRange(await db.SquadMembers.Where(m => m.PlayerId == fighterOwner && m.PlayerHeroId == fighter.FighterId).ToListAsync(ct));
        }
        string? completionCode = null;
        if (!cancelled && result.Outcome == CombatOutcome.AttackerWin)
        {
            if (battle.ProfileId == DevCombatProfile.Id)
            {
                var wallet = await db.Set<CombatTestWallet>().SingleOrDefaultAsync(w => w.PlayerId == owner, ct);
                if (wallet is null) { wallet = new CombatTestWallet { PlayerId = owner }; db.Add(wallet); }
                wallet.Tokens = checked(wallet.Tokens + snapshot.WinTestTokens);
            }
            bool firstClear = battle.Kind == "campaign" && !await db.Set<CampaignClear>()
                .AnyAsync(x => x.PlayerId == owner && x.StageId == battle.TargetId, ct);
            if (battle.ProfileId == WorldCombatProfile.Id || firstClear)
            {
                var player = await db.Players.SingleAsync(x => x.Id == owner, ct);
                player.Platinum = RewardBalance.Add(player.Platinum, snapshot.Platinum);
                player.SpiritEnergy = RewardBalance.Add(player.SpiritEnergy, snapshot.Spirit);
                var xp = ExperienceProgression.GrantExperience(player.Level, player.Experience, snapshot.Experience);
                player.Level = xp.Level;
                player.Experience = xp.Experience;
            }
            if (firstClear)
            {
                db.Add(new CampaignClear { PlayerId = owner, StageId = battle.TargetId, BattleId = battle.Id, ClearedAtUtc = now });
                var advancement = await db.PlayerHeroLevelResources.SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
                if (advancement is null) { advancement = new() { PlayerId = owner }; db.Add(advancement); }
                advancement.Badges = RewardBalance.Add(advancement.Badges, snapshot.Badges);
            }
            if (battle.Kind == "city")
            {
                var membership = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
                if (membership is not null && membership.GuildId == snapshot.CaptureGuildId && membership.Role is "leader" or "officer")
                {
                    await EstateCommands.LockGuildAsync(db, membership.GuildId, ct);
                    int limit = 1 + checked((int)await EstateCommands.GuildBonusAsync(db, membership.GuildId, "guild-territory", ct));
                    if (await db.Cities.CountAsync(x => x.CastleOwnerGuildId == membership.GuildId, ct) < limit)
                    {
                        var city = await db.Cities.SingleAsync(x => x.Id == battle.CityId, ct);
                        city.CastleOwnerGuildId = membership.GuildId;
                        var name = string.IsNullOrWhiteSpace(city.Name) ? $"Город {city.Id}" : city.Name;
                        GuildActivity.Log(db, membership.GuildId, "battle", $"Гильдия захватывает «{name}»", now);
                        await db.SaveChangesAsync(ct);
                        await WorldAccess.OpenCentralIfReadyAsync(db, ct);
                        completionCode = "CITY_CAPTURED";
                    }
                    else completionCode = "GUILD_TERRITORY_LIMIT";
                }
            }
            else if (battle.Kind == "camp")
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
            else if (battle.Kind == "dungeon")
            {
                // Reserve the date of entry: a battle crossing midnight belongs to its start day.
                db.DungeonCompletions.Add(new DungeonCompletion { PlayerId = owner, DungeonId = battle.TargetId,
                    CompletedOn = DateOnly.FromDateTime(battle.StartedAtUtc), CompletedAtUtc = now });
            }
        }
        if (!cancelled && battle.ProfileId == WorldCombatProfile.Id && battle.Kind is "camp" or "dungeon")
        {
            var member = await db.Set<GuildMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.PlayerId == owner, ct);
            if (member is not null && battle.StartedAtUtc >= (member.JoinedAtUtc ?? DateTime.UnixEpoch))
            {
                await EstateCommands.LockGuildAsync(db, member.GuildId, ct);
                var name = await db.Players.Where(x => x.Id == owner).Select(x => x.Username).SingleAsync(ct);
                var location = battle.Kind == "camp" ? "лагере" : "подземелье";
                var outcome = result.Outcome == CombatOutcome.AttackerWin ? "побеждает" : result.Outcome == CombatOutcome.Draw ? "играет вничью" : "терпит поражение";
                GuildActivity.Log(db, member.GuildId, "battle", $"{name} {outcome} в {location}", now);
            }
        }
        var journey = await db.Set<March>().SingleOrDefaultAsync(x => x.BattleId == battle.Id && x.OwnerId == owner && x.Active, ct);
        if (journey is not null)
        {
            journey.Status = "returning";
            journey.ResultCode = completionCode ?? result.Outcome.ToString();
            journey.ArrivesAtUtc = now.AddTicks(journey.TravelTicks);
        }
        db.RemoveRange(await db.Set<BattleReservation>().Where(x => x.BattleId == battle.Id).ToListAsync(ct));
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
        var b = await db.Set<Battle>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == id && (b.PlayerId == owner || b.DefendingPlayerId == owner), ct);
        return b is null ? BattleReply.Error("NOT_FOUND") : new("OK", View(b));
    }
    private static int RollReward(int min, int max, CombatRandom random) =>
        checked(min + (int)decimal.Floor(random.NextRoll() * ((long)max - min + 1)));
    private static bool Valid(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 64;
    private static BattleView View(Battle b)
    {
        var result = !b.Active && b.FinalResultJson is not null ? JsonSerializer.Deserialize<CombatResult>(b.FinalResultJson) : null;
        return new(b.Id, b.Kind, b.TargetId, b.SquadId, b.ProfileId, b.ProfileId == DevCombatProfile.Id, b.Active, b.Cancelled,
            b.StartedAtUtc, b.ReadyAtUtc, b.FinishedAtUtc, result,
            !b.Active && !b.Cancelled && result?.Outcome == CombatOutcome.AttackerWin ? JsonSerializer.Deserialize<BattleSnapshot>(b.SnapshotJson)!.WinTestTokens : 0,
            !b.Active && !b.Cancelled && b.ProfileId is WorldCombatProfile.Id or CampaignCombatProfile.Id && result?.Outcome == CombatOutcome.AttackerWin
                ? Reward(JsonSerializer.Deserialize<BattleSnapshot>(b.SnapshotJson)!) : null);
    }
    private static BattleReward Reward(BattleSnapshot snapshot) => new(snapshot.Platinum, snapshot.Spirit, snapshot.Experience, snapshot.Badges);
    private static CombatResult CancelAt(BattleSnapshot snapshot, CombatResult planned, TimeSpan elapsed)
    {
        decimal seconds = Math.Max(0m, elapsed.Ticks / (decimal)TimeSpan.TicksPerSecond);
        // A tick is indivisible: attacks and its dev-effect phase are retained together.
        var events = planned.Events.Where(e => e.TimeSeconds <= seconds).ToArray();
        var states = snapshot.Attackers.Concat(snapshot.Defenders).Select(f => new CombatFinalState(f.Side, f.Position, f.FighterId,
            f.Stats.CurrentHealth - events.Where(e => e.TargetSide == f.Side && e.TargetFighterId == f.FighterId).Sum(e => e.AppliedDamage - e.AppliedHealing), f.Wave)).ToArray();
        return new(CombatOutcome.DefenderWin, seconds,
            events.Where(e => e.Side == CombatSide.Attacker).Sum(e => e.AppliedDamage),
            events.Where(e => e.Side == CombatSide.Defender).Sum(e => e.AppliedDamage), states, events, planned.Seed, planned.HealthRegenEnabled);
    }
}
