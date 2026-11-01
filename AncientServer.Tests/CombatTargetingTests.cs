using AncientServer.Services.Combat;

namespace AncientServer.Tests;

/// <summary>
/// Выбор цели обычной атаки (задача C03; ai-memory/COMBAT-SPEC.md §5.1–§5.3) и расстановка 3+2
/// (§3.1). Правила — решения владельца 01.11.2026: сначала живой противник переднего ряда с
/// наименьшим **абсолютным** текущим HP, затем задний ряд; равенства — позиция, затем `fighterId`,
/// без случайности. Тесты работают только с числами: ни БД, ни контроллеров.
/// </summary>
public sealed class CombatTargetingTests
{
    private static CombatFighter Fighter(CombatSide side, int position, decimal health, string? id = null)
        => new(
            side,
            position,
            id ?? $"{side}-{position}",
            new CombatantStats(
                attack: 10m,
                attackSpeed: 60m,
                armor: 0m,
                magicResist: 0m,
                dodge: 0m,
                critChance: 0m,
                maxHealth: health,
                currentHealth: health));

    [Fact]
    public void FrontRow_IsChosenBeforeBackRow_EvenWithHigherHealth()
    {
        var front = Fighter(CombatSide.Defender, 1, 500m);
        var back = Fighter(CombatSide.Defender, 4, 10m);

        var target = CombatTargeting.Select(
            new[] { back, front }, CombatSide.Defender, fighter => fighter.Stats.CurrentHealth);

        Assert.Same(front, target);
    }

    [Fact]
    public void FrontRow_LowestAbsoluteHealthWins_NotPercentage()
    {
        var first = Fighter(CombatSide.Defender, 1, 300m);
        var second = Fighter(CombatSide.Defender, 2, 100m);
        var third = Fighter(CombatSide.Defender, 3, 200m);

        var target = CombatTargeting.Select(
            new[] { first, second, third }, CombatSide.Defender, fighter => fighter.Stats.CurrentHealth);

        Assert.Same(second, target);
    }

    [Fact]
    public void EqualHealth_InSameRow_LowerPositionWins_ThenFighterId()
    {
        var positionTwo = Fighter(CombatSide.Defender, 2, 100m);
        var positionOne = Fighter(CombatSide.Defender, 1, 100m);

        var byPosition = CombatTargeting.Select(
            new[] { positionTwo, positionOne }, CombatSide.Defender, fighter => fighter.Stats.CurrentHealth);
        Assert.Same(positionOne, byPosition);

        // Одинаковые позиция и HP возможны только при разных id (например, разные источники);
        // равенство разрешается стабильно по ordinal-порядку идентификатора, без случайной цели.
        var alpha = Fighter(CombatSide.Defender, 1, 100m, "alpha");
        var beta = Fighter(CombatSide.Defender, 1, 100m, "beta");
        var byId = CombatTargeting.Select(
            new[] { beta, alpha }, CombatSide.Defender, fighter => fighter.Stats.CurrentHealth);
        Assert.Same(alpha, byId);
    }

    [Fact]
    public void BackRow_IsChosenOnlyWhenFrontRowIsDead()
    {
        var front = Fighter(CombatSide.Defender, 1, 50m);
        var backHigh = Fighter(CombatSide.Defender, 4, 500m);
        var backLow = Fighter(CombatSide.Defender, 5, 400m);

        var target = CombatTargeting.Select(
            new[] { front, backHigh, backLow },
            CombatSide.Defender,
            fighter => ReferenceEquals(fighter, front) ? 0m : fighter.Stats.CurrentHealth);

        Assert.Same(backLow, target);
    }

    [Fact]
    public void OwnSide_IsNeverChosen_AndNoLivingEnemyGivesNull()
    {
        var own = Fighter(CombatSide.Attacker, 1, 10m);
        var enemy = Fighter(CombatSide.Defender, 1, 900m);

        Assert.Same(enemy, CombatTargeting.Select(
            new[] { own, enemy }, CombatSide.Defender, fighter => fighter.Stats.CurrentHealth));

        Assert.Null(CombatTargeting.Select(
            new[] { own, enemy }, CombatSide.Defender, _ => 0m));
    }

    [Fact]
    public void Formation_IsThreeFrontTwoBack()
    {
        Assert.Equal(CombatRow.Front, CombatFormation.RowOf(1));
        Assert.Equal(CombatRow.Front, CombatFormation.RowOf(2));
        Assert.Equal(CombatRow.Front, CombatFormation.RowOf(3));
        Assert.Equal(CombatRow.Back, CombatFormation.RowOf(4));
        Assert.Equal(CombatRow.Back, CombatFormation.RowOf(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatFormation.RowOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatFormation.RowOf(6));
        Assert.Equal(CombatSide.Defender, CombatFormation.Opposite(CombatSide.Attacker));
        Assert.Equal(CombatSide.Attacker, CombatFormation.Opposite(CombatSide.Defender));
    }

    [Fact]
    public void AttackInterval_IsSixtySecondsOverAttackSpeed()
    {
        Assert.Equal(1m, CombatTiming.AttackIntervalSeconds(60m));
        Assert.Equal(60m / 69m, CombatTiming.AttackIntervalSeconds(69m)); // ASPD 69 из книги
        Assert.Equal(60m / 34.5m, CombatTiming.AttackIntervalSeconds(34.5m)); // тот же воитель при 50 %
        Assert.Equal(0m, CombatTiming.AttackIntervalSeconds(0m)); // ASPD = 0 — ударов нет (§4.6)
        Assert.True(CombatTiming.AttacksAtAll(60m));
        Assert.False(CombatTiming.AttacksAtAll(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatTiming.AttackIntervalSeconds(-1m));
    }
}
