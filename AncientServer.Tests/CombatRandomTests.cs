using AncientServer.Services.Combat;

namespace AncientServer.Tests;

/// <summary>
/// Источник случайности боя (задача C02; COMBAT-SPEC §8.3, техническое предложение T-09).
/// Ожидаемые значения потока посчитаны независимой реализацией того же алгоритма
/// (SplitMix64-затравка + xoshiro256**, эталонный переход) и зафиксированы здесь как оракул:
/// так проверяется не только «два вызова совпали», но и сам алгоритм.
///
/// Тесты работают только с числами: ни БД, ни сервера, ни системного `Random`.
/// </summary>
public sealed class CombatRandomTests
{
    [Fact]
    public void NextUInt64_MatchesReferenceSequence_ForSeed42()
    {
        var random = new CombatRandom(42UL);

        Assert.Equal(1546998764402558742UL, random.NextUInt64());
        Assert.Equal(6990951692964543102UL, random.NextUInt64());
        Assert.Equal(12544586762248559009UL, random.NextUInt64());
        Assert.Equal(17057574109182124193UL, random.NextUInt64());
    }

    [Fact]
    public void NextBits53_MatchesReferenceSequence_ForSeedZero()
    {
        var random = new CombatRandom(0UL);

        // bits53 = nextUInt64 >> 11; seed 0 разворачивается SplitMix64 в ненулевое состояние.
        Assert.Equal(5415695640260286UL, random.NextBits53());
        Assert.Equal(6735350249106120UL, random.NextBits53());
        Assert.Equal(927921571702396UL, random.NextBits53());
        Assert.NotEqual(0UL, random.NextUInt64());
    }

    [Fact]
    public void SameSeed_ProducesSameValues_DifferentSeed_Differs()
    {
        var first = new CombatRandom(20261101UL);
        var second = new CombatRandom(20261101UL);
        var other = new CombatRandom(20261102UL);

        var firstValues = Enumerable.Range(0, 8).Select(_ => first.NextUInt64()).ToArray();
        var secondValues = Enumerable.Range(0, 8).Select(_ => second.NextUInt64()).ToArray();
        var otherValues = Enumerable.Range(0, 8).Select(_ => other.NextUInt64()).ToArray();

        Assert.Equal(firstValues, secondValues);
        Assert.NotEqual(firstValues, otherValues);
    }

    [Fact]
    public void NextRoll_StaysInHalfOpenUnitInterval_AndMatchesBits53()
    {
        var random = new CombatRandom(7UL);
        var probe = new CombatRandom(7UL);

        for (int i = 0; i < 500; i++)
        {
            decimal roll = random.NextRoll();
            Assert.True(roll >= 0m && roll < 1m);
            Assert.Equal(probe.NextBits53() / (decimal)CombatRandom.RollScale, roll);
        }
    }

    [Fact]
    public void RollBelow_ThresholdZero_NeverRolls_ThresholdOne_AlwaysRolls()
    {
        var random = new CombatRandom(123UL);

        // Порог 0 и 1 всё равно расходуют значение потока: события RNG не пропускаются.
        for (int i = 0; i < 200; i++)
        {
            Assert.False(random.RollBelow(0m));
            Assert.True(random.RollBelow(1m));
        }
    }

    [Fact]
    public void RollBelow_ConsumesExactlyOneValue()
    {
        var random = new CombatRandom(99UL);
        var probe = new CombatRandom(99UL);

        Assert.False(random.RollBelow(0m));
        probe.NextUInt64(); // ровно один бросок уклонения/крита

        Assert.Equal(probe.NextUInt64(), random.NextUInt64());
    }

    [Fact]
    public void RollBelow_RejectsThresholdsOutsideUnitInterval()
    {
        var random = new CombatRandom(1UL);

        Assert.Throws<ArgumentOutOfRangeException>(() => random.RollBelow(-0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => random.RollBelow(1.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => random.RollBelow(decimal.MaxValue));
    }

    [Fact]
    public void ThresholdHalfAGridStepAboveRoll_DoesNotLoseProbabilityByTruncation()
    {
        ulong bits = new CombatRandom(42).NextBits53();
        decimal threshold = (bits + 0.5m) / CombatRandom.RollScale;
        Assert.True(new CombatRandom(42).RollBelow(threshold));
        Assert.False(new CombatRandom(42).RollBelow((bits - 0.5m) / CombatRandom.RollScale));
    }

    [Fact]
    public void RollBelow_IsMonotoneInThreshold()
    {
        // При одном и том же значении потока меньший порог не может дать «уклонение»,
        // если его не дал больший: сравнение строгое `roll < threshold × 2^53`.
        for (ulong seed = 0; seed < 32; seed++)
        {
            decimal roll = new CombatRandom(seed).NextRoll();
            decimal threshold = Math.Min(1m, roll + 0.01m); // заведомо выше доли, с запасом от усечения

            Assert.True(new CombatRandom(seed).RollBelow(threshold));
            Assert.False(new CombatRandom(seed).RollBelow(Math.Max(0m, roll - 0.01m)));
        }
    }
}
