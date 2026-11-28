namespace AncientServer.Services.Combat;

// Explicit provisional NPC/skill/reward profile. Does not impersonate workbook data.
internal static class WorldCombatProfile
{
    public const string Id = "world.combat.provisional.v1";
    public static CombatFighter[] Defenders(int level, bool dungeon)
    {
        int bounded = Math.Clamp(level, 1, 250);
        var balance = CompletionBalance.Data;
        decimal power = bounded * (dungeon ? balance.NpcDungeonMultiplier : 1m);
        return Enumerable.Range(1, 5).Select(p => new CombatFighter(CombatSide.Defender, p,
            $"world.npc.{p}", new CombatantStats(balance.NpcAttackPerLevel * power, balance.NpcAttackSpeed, balance.NpcDefensePerLevel * power, balance.NpcDefensePerLevel * power,
                .02m, .05m, balance.NpcHealthPerLevel * power, balance.NpcHealthPerLevel * power), p > 3 ? DamageType.Magical : DamageType.Physical)).ToArray();
    }
}
