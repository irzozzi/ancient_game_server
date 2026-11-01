namespace AncientServer.Services.Combat;

/// <summary>
/// Детерминированный источник случайности боя (задача C02; техническое предложение T-09,
/// ai-memory/COMBAT-SPEC.md §8.3). Один экземпляр — один бой: поток значений зависит только
/// от seed и порядка обращений, поэтому одинаковый вход даёт тот же журнал и тот же результат.
///
/// Алгоритм зафиксирован в коде, а не взят из библиотеки: <see cref="System.Random"/> нельзя,
/// потому что его алгоритм не гарантирован между версиями .NET. Затравка разворачивается
/// SplitMix64 в четыре 64-битных слова состояния, далее используется xoshiro256**.
/// </summary>
public sealed class CombatRandom
{
    /// <summary>
    /// Знаменатель доли: `2^53`. Доля берётся из 53 старших бит очередного значения, поэтому
    /// она всегда лежит в `[0, 1)` и не зависит от точности деления `decimal` при сравнении.
    /// </summary>
    public const ulong RollScale = 1UL << 53;

    private const ulong GoldenGamma = 0x9E3779B97F4A7C15UL;
    private const ulong Mix1 = 0xBF58476D1CE4E5B9UL;
    private const ulong Mix2 = 0x94D049BB133111EBUL;

    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    /// <summary>
    /// Создаёт генератор для боя. Seed — 64-битное целое; его генерирует и сохраняет сервер
    /// при старте боя (COMBAT-SPEC §8.3), клиент seed не выбирает.
    /// </summary>
    public CombatRandom(ulong seed)
    {
        ulong state = seed;
        _s0 = SplitMix64(ref state);
        _s1 = SplitMix64(ref state);
        _s2 = SplitMix64(ref state);
        _s3 = SplitMix64(ref state);

        // xoshiro256** не допускает полностью нулевого состояния; SplitMix64 его не даёт,
        // но защита оставлена, чтобы генератор не выродился при любом будущем изменении затравки.
        if ((_s0 | _s1 | _s2 | _s3) == 0UL) _s0 = 1UL;
    }

    /// <summary>Следующее 64-битное значение потока (xoshiro256**).</summary>
    public ulong NextUInt64()
    {
        ulong result = RotateLeft(_s1 * 5UL, 7) * 9UL;
        ulong t = _s1 << 17;

        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = RotateLeft(_s3, 45);

        return result;
    }

    /// <summary>53 старших бита — целочисленное представление доли `[0, 2^53)`.</summary>
    public ulong NextBits53() => NextUInt64() >> 11;

    /// <summary>
    /// Следующая доля в `[0, 1)`: `(nextUInt64 >> 11) / 2^53` (COMBAT-SPEC §8.3).
    /// Нужна для журнала и тестов; сравнение с порогом делает <see cref="RollBelow"/>.
    /// </summary>
    public decimal NextRoll() => NextBits53() / (decimal)RollScale;

    /// <summary>
    /// Проверка «доля меньше порога»: `roll &lt; threshold`, где `roll = bits53 / 2^53`.
    /// Значение потока расходуется **всегда**, даже при пороге `0` или `1`: порядок обращений
    /// к генератору фиксирован (COMBAT-SPEC §8.2), и пропуск броска сломал бы воспроизводимость.
    /// Сравнение без усечения: `bits53 &lt; threshold × 2^53`, поэтому не зависит от
    /// точности деления `decimal`.
    /// </summary>
    /// <param name="threshold">Порог из профиля бойца; должен лежать в `[0, 1]` (T-08).</param>
    public bool RollBelow(decimal threshold)
    {
        if (threshold < 0m || threshold > 1m)
            throw new ArgumentOutOfRangeException(nameof(threshold));

        ulong roll = NextBits53();
        return roll < threshold * RollScale;
    }

    private static ulong SplitMix64(ref ulong state)
    {
        state += GoldenGamma;
        ulong z = state;
        z = (z ^ (z >> 30)) * Mix1;
        z = (z ^ (z >> 27)) * Mix2;
        return z ^ (z >> 31);
    }

    private static ulong RotateLeft(ulong value, int bits) => (value << bits) | (value >> (64 - bits));
}
