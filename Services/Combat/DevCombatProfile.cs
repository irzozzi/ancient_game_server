namespace AncientServer.Services.Combat;

// Owner explicitly authorized ALL unresolved C05/C06 content as test stubs on 2026-11-01.
// No dependency on broken mob workbook formulas, no substitution of hero balance for mobs.
internal static class DevCombatProfile
{
    public const string Id = "dev.combat.v1";
    public const int WinTokens = 10;
    public const int EntryCost = 0;
    public static CombatFighter[] Defenders() => new[]
    {
        Mob(1, 24m, 60m, 200m), Mob(2, 24m, 60m, 200m), Mob(3, 20m, 50m, 150m),
        Mob(4, 20m, 50m, 140m), Mob(5, 16m, 50m, 160m)
    };
    private static CombatFighter Mob(int p, decimal atk, decimal speed, decimal hp) =>
        new(CombatSide.Defender, p, $"dev.mob.{p}", new CombatantStats(atk, speed, 0, 0, 0, 0, hp, hp),
            p <= 3 ? DamageType.Physical : DamageType.Magical);
    // Temporary explicit damage-class mapping; not an approved real skill/balance rule.
    public static DamageType AttackType(HeroClass heroClass) => heroClass is HeroClass.Sorcerer or HeroClass.Healer
        ? DamageType.Magical : DamageType.Physical;
}
