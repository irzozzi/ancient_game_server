namespace AncientServer.Services.Combat;

internal static class CampaignCombatProfile
{
    public const string Id = "campaign.combat.provisional.v1";

    // Translate workbook power, levels and allowed enemy classes into playable stats.
    // The team's turn order, targeting and damage still use the shared combat simulator.
    public static CombatFighter[] Defenders(CampaignStage stage)
    {
        decimal power = stage.Power / 1000m;
        decimal level = (stage.MinLevel + stage.MaxLevel) / 2m;
        string[] roles = stage.Formation switch
        {
            "воит" => ["warrior", "warrior", "warrior", "warrior", "warrior"],
            "охот" => ["hunter", "hunter", "hunter", "hunter", "hunter"],
            "воит и охот" => ["warrior", "warrior", "warrior", "hunter", "hunter"],
            "воит и чар" or "" => ["warrior", "warrior", "warrior", "mage", "mage"],
            _ => ["warrior", "warrior", "hunter", "mage", "healer"]
        };
        return roles.Select((role, index) =>
        {
            int position = index + 1;
            bool front = position <= 3;
            decimal health = (28m + 27m * power + 4m * level) * (front ? 1.15m : .8m);
            var stats = new CombatantStats((4m + 4m * power + level) * (front ? 1m : 1.2m),
                front ? 50m : 42m, 5m + 6m * level, 5m + 5m * level, .02m, .05m, health, health);
            return new CombatFighter(CombatSide.Defender, position, $"campaign.npc.{position}.{role}", stats,
                role is "mage" or "healer" ? DamageType.Magical : DamageType.Physical);
        }).ToArray();
    }

    public static string ClassName(string fighterId, int position) => fighterId.Split('.').Last() switch
    {
        "warrior" => "Воитель",
        "hunter" => "Охотник",
        "mage" => "Чародей",
        "healer" => "Целитель",
        _ => position > 3 ? "Чародей" : "Воитель"
    };
}
