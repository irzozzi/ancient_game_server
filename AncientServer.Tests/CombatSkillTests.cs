using AncientServer.Services.Combat;

namespace AncientServer.Tests;
public sealed class CombatSkillTests
{
    private static CombatFighter F(CombatSide side, int p, decimal atk, decimal hp = 1000, decimal speed = 60, DamageType? type = null) =>
        new(side, p, $"{side}{p}", new(atk, speed, 0, 0, 0, 0, hp, hp), type);
    [Fact]
    public void DevStrike_ActivatesOncePerSurvivingActor_UsesSharedDamageAndCannotRecurse()
    {
        var r = CombatSimulator.Run(new[] { F(CombatSide.Attacker, 1, 2) }, new[] { F(CombatSide.Defender, 1, 1) }, 10, enableTestStrike: true);
        var extra = r.Events.Where(e => e.EffectId == "dev.test-strike.v1").ToArray();
        Assert.Equal(2, extra.Length);
        Assert.All(extra, e => { Assert.Equal(0m, e.TimeSeconds); Assert.Equal(e.Side == CombatSide.Attacker ? 2m : 1m, e.RawDamage); });
        Assert.Equal(242m, r.AttackerDamage);
        Assert.Equal(121m, r.DefenderDamage);
    }
    [Fact]
    public void DeadActor_DoesNotUseSkill_AndBattleEndPreventsAnyExtraDamage()
    {
        var r = CombatSimulator.Run(new[] { F(CombatSide.Attacker, 1, 100) }, new[] { F(CombatSide.Defender, 1, 1, 5) }, 1, enableTestStrike: true);
        Assert.Equal(CombatOutcome.AttackerWin, r.Outcome);
        Assert.DoesNotContain(r.Events, e => e.EffectId is not null);
        Assert.Equal(5m, r.AttackerDamage);
    }
    [Fact]
    public void DeadActor_DoesNotActivateWhileItsAllySurvives()
    {
        var r = CombatSimulator.Run(new[] { F(CombatSide.Attacker, 1, 100) },
            new[] { F(CombatSide.Defender, 1, 1, 5), F(CombatSide.Defender, 2, 1) }, 1, enableTestStrike: true);
        Assert.DoesNotContain(r.Events, e => e.FighterId == "Defender1" && e.EffectId is not null);
        Assert.Equal(2, r.Events.Count(e => e.EffectId is not null));
    }
    [Fact]
    public void MixedDamageTypes_UseEachActorsDefenseChannel()
    {
        var target = new CombatFighter(CombatSide.Defender, 1, "target", new(0, 0, 100, 0, 0, 0, 10000, 10000));
        var r = CombatSimulator.Run(new[] { F(CombatSide.Attacker, 1, 10, type: DamageType.Physical), F(CombatSide.Attacker, 2, 10, type: DamageType.Magical) }, new[] { target }, 1);
        Assert.Equal(5m, r.Events.First(e => e.FighterId == "Attacker1").RawDamage);
        Assert.Equal(10m, r.Events.First(e => e.FighterId == "Attacker2").RawDamage);
    }
    [Fact]
    public void TinySpeed_CannotOverflowSchedule_AndDuplicateIdentityIsRejected()
    {
        var a = F(CombatSide.Attacker, 1, 1, speed: 0.0000000000000000000000000001m);
        var b = F(CombatSide.Defender, 1, 0, speed: 0);
        Assert.Single(CombatSimulator.Run(new[] { a }, new[] { b }, 1).Events);
        var dup = new CombatFighter(CombatSide.Attacker, 2, a.FighterId, a.Stats);
        Assert.Throws<ArgumentException>(() => CombatSimulator.Run(new[] { a, dup }, new[] { b }, 1));
    }
}
