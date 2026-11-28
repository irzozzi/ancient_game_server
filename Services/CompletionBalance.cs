using System.Text.Json;
namespace AncientServer.Services;

// Incomplete game-design values are isolated from workbook-derived catalogs.
internal sealed record CompletionBalanceDocument(string Version, int SummonPlatinum, int DuplicateFragments,
    int StarFragmentsPerCurrentStar, int MarchCarry, int GatherUnitsPerSecond, int GuildHelpSeconds, int GuildHelpLimit,
    int BadgePlatinum, decimal MarchUnitsPerSecond, int ShardTierLevelStep, decimal SkillDamageMultiplier,
    decimal NpcAttackPerLevel, decimal NpcHealthPerLevel, decimal NpcDefensePerLevel, decimal NpcAttackSpeed, decimal NpcDungeonMultiplier,
    int ForgePlatinumPerLevel, int ForgeSpiritPerLevel, int FaithFollowersPerLevel, int FaithSpiritPerLevel,
    decimal FaithHealthPerLevel, decimal EquipmentAttackPerLevel, decimal EquipmentHealthPerLevel, int EquipmentArmorPerLevel,
    int FaithBasePerHour, int FaithBufferPerCapital);
internal static class CompletionBalance
{
    public static CompletionBalanceDocument Data { get; } = Load();
    private static CompletionBalanceDocument Load()
    {
        using var stream = typeof(CompletionBalance).Assembly.GetManifestResourceStream("AncientServer.Content.completion-provisional.v1.json")!;
        var data = JsonSerializer.Deserialize<CompletionBalanceDocument>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (data.SummonPlatinum < 1 || data.DuplicateFragments < 1 || data.StarFragmentsPerCurrentStar < 1 ||
            data.MarchCarry < 1 || data.GatherUnitsPerSecond < 1 || data.GuildHelpSeconds < 1 || data.GuildHelpLimit < 1 || data.BadgePlatinum < 1 || data.MarchUnitsPerSecond <= 0 || data.ShardTierLevelStep < 1 ||
            data.SkillDamageMultiplier <= 0 || data.NpcAttackPerLevel < 0 || data.NpcHealthPerLevel <= 0 || data.NpcDefensePerLevel < 0 ||
            data.NpcAttackSpeed < 0 || data.NpcDungeonMultiplier <= 0 || data.ForgePlatinumPerLevel < 0 || data.ForgeSpiritPerLevel < 0 ||
            data.FaithFollowersPerLevel < 1 || data.FaithSpiritPerLevel < 0 || data.FaithHealthPerLevel < 0 ||
            data.EquipmentAttackPerLevel < 0 || data.EquipmentHealthPerLevel < 0 || data.EquipmentArmorPerLevel < 0 ||
            data.FaithBasePerHour < 1 || data.FaithBufferPerCapital < 1)
            throw new InvalidOperationException("Invalid provisional completion balance");
        return data;
    }
}
