using AncientServer.Services.Combat;
namespace AncientServer.Tests;

public sealed class WorldCombatRulesTests
{
    [Fact]
    public void Regeneration_IsJournalled_Capped_AndNeverCountsAsDamage()
    {
        var a = new CombatFighter(CombatSide.Attacker, 1, "a", new(1, 60, 0, 0, 0, 0, 100, 50, healthRegen: 3));
        var b = new CombatFighter(CombatSide.Defender, 1, "b", new(1, 60, 0, 0, 0, 0, 1000, 1000));
        var result = CombatSimulator.Run(new[] { a }, new[] { b }, 1, enableHealthRegen: true);
        Assert.True(result.HealthRegenEnabled);
        Assert.Contains(result.Events, x => x.AppliedHealing > 0);
        Assert.All(result.FinalStates, x => Assert.InRange(x.Health, 0, x.Side == CombatSide.Attacker ? 100 : 1000));
        Assert.Equal(result.Events.Where(x => x.Side == CombatSide.Defender).Sum(x => x.AppliedDamage), result.DefenderDamage);
        Assert.Equal(result.Events.Where(x => x.Side == CombatSide.Attacker).Sum(x => x.AppliedDamage), result.AttackerDamage);
        Assert.True(result.DefenderDamage > 50 - result.FinalStateOf(CombatSide.Attacker, 1).Health);
    }
    [Fact]
    public void EnergyActivatesSkill_AndSameSeedReplaysExactly()
    {
        var a = new CombatFighter(CombatSide.Attacker, 1, "a", new(1, 60, 0, 0, 0, 0, 1000, 1000, energyPerHit: 50));
        var b = new CombatFighter(CombatSide.Defender, 1, "b", new(1, 60, 0, 0, 0, 0, 1000, 1000));
        var first = CombatSimulator.Run(new[] { a }, new[] { b }, 9, enableSkills: true);
        var second = CombatSimulator.Run(new[] { a }, new[] { b }, 9, enableSkills: true);
        Assert.Contains(first.Events, x => x.EffectId == "provisional.power-strike.v1");
        Assert.DoesNotContain(first.Events, x => x.EffectId == "dev.test-strike.v1");
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first), System.Text.Json.JsonSerializer.Serialize(second));
    }
    [Fact]
    public void DeadFighterCannotRegenerate()
    {
        var a = new CombatFighter(CombatSide.Attacker, 1, "a", new(100, 60, 0, 0, 0, 0, 100, 100));
        var b = new CombatFighter(CombatSide.Defender, 1, "b", new(1, 0, 0, 0, 0, 0, 10, 10, healthRegen: 100));
        var result = CombatSimulator.Run(new[] { a }, new[] { b }, 1, enableHealthRegen: true);
        Assert.Equal(CombatOutcome.AttackerWin, result.Outcome);
        Assert.Equal(0, result.FinalStateOf(CombatSide.Defender, 1).Health);
        Assert.DoesNotContain(result.Events, x => x.AppliedHealing > 0);
    }
}
