namespace AncientServer.Services.Combat;

// A defending wave contains at most five fighters. Survivors carry HP forward;
// no rewards are paid between waves and the final capture requires defeating every wave.
internal static class CombatWaves
{
    public static CombatResult Run(IReadOnlyList<CombatFighter> attackers, IReadOnlyList<CombatFighter[]> waves, ulong seed,
        bool worldProfile)
    {
        if (waves.Count is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(waves));
        if (waves.SelectMany(x => x).Select(x => x.FighterId).Distinct(StringComparer.Ordinal).Count() != waves.Sum(x => x.Length))
            throw new ArgumentException("A defender cannot occur in multiple waves", nameof(waves));
        var current = attackers.ToArray();
        var events = new List<CombatEvent>();
        var states = new Dictionary<(CombatSide, string), CombatFinalState>();
        foreach (var f in attackers) states[(f.Side, f.FighterId)] = new(f.Side, f.Position, f.FighterId, f.Stats.CurrentHealth);
        for (int wave = 0; wave < waves.Count; wave++)
            foreach (var f in waves[wave]) states[(f.Side, f.FighterId)] = new(f.Side, f.Position, f.FighterId, f.Stats.CurrentHealth, wave + 1);
        decimal elapsed = 0m, attackDamage = 0m, defenceDamage = 0m;
        CombatOutcome outcome = CombatOutcome.DefenderWin;
        for (int wave = 0; wave < waves.Count; wave++)
        {
            var result = CombatSimulator.Run(current, waves[wave], unchecked(seed + (ulong)wave),
                enableTestStrike: !worldProfile, enableHealthRegen: worldProfile, enableSkills: worldProfile);
            foreach (var entry in result.Events) events.Add(entry with { TimeSeconds = entry.TimeSeconds + elapsed, Wave = wave + 1 });
            if (events.Count > CombatSimulator.MaxEvents) throw new InvalidOperationException("Wave event budget exceeded");
            elapsed += result.DurationSeconds; attackDamage += result.AttackerDamage; defenceDamage += result.DefenderDamage;
            foreach (var state in result.FinalStates) states[(state.Side, state.FighterId)] = state with { Wave = state.Side == CombatSide.Defender ? wave + 1 : 1 };
            outcome = result.Outcome;
            if (outcome != CombatOutcome.AttackerWin) break;
            current = current.Where(x => states[(x.Side, x.FighterId)].Health > 0).Select(x => Carry(x, states[(x.Side, x.FighterId)].Health)).ToArray();
        }
        return new(outcome, elapsed, attackDamage, defenceDamage, states.Values.OrderBy(x => x.Side).ThenBy(x => x.Position).ThenBy(x => x.FighterId, StringComparer.Ordinal).ToArray(),
            events, seed, worldProfile);
    }
    private static CombatFighter Carry(CombatFighter fighter, decimal hp)
    {
        var s = fighter.Stats;
        decimal ratio = hp / s.CurrentHealth;
        var stats = new CombatantStats(s.Attack * ratio, s.AttackSpeed * ratio, s.Armor * ratio, s.MagicResist * ratio,
            Math.Min(1m, s.Dodge * ratio), Math.Min(1m, s.CritChance * ratio), s.MaxHealth, hp,
            s.HealthRegen * ratio, s.EnergyRegen * ratio, s.EnergyPerHit * ratio, s.EnergyPerDamage * ratio);
        return new(fighter.Side, fighter.Position, fighter.FighterId, stats, fighter.DamageType);
    }
}
