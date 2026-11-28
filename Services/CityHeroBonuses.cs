using System.Globalization;
using System.Text.RegularExpressions;
namespace AncientServer.Services;

internal static class CityHeroBonuses
{
    // Typed interpretation of workbook text. Flat values add; percentages multiply;
    // chance percentages are percentage points. Class/species selectors must match.
    public static HeroStats Apply(HeroStats stats, HeroTemplate template, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return stats;
        string normalized = Regex.Replace(text.Trim().ToLowerInvariant(), @"\s+", " ");
        var match = Regex.Match(normalized, @"^(?<stat>.+?)\s*\+\s*(?<value>\d+(?:[.,]\d+)?)\s*(?<percent>%?)\s*(?<target>.+)$");
        if (!match.Success) return stats;
        string target = match.Groups["target"].Value;
        bool applies = target == template.HeroClass.ToLowerInvariant() || target == template.Kind.ToLowerInvariant() ||
            (target == "чел" && template.Kind == "человек");
        if (!applies) return stats;
        decimal amount = decimal.Parse(match.Groups["value"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        bool percent = match.Groups["percent"].Value == "%";
        decimal Scale(decimal value) => percent ? value * (1 + amount / 100m) : value + amount;
        return match.Groups["stat"].Value.Trim() switch
        {
            "сила атаки" => stats with { Attack = Scale(stats.Attack) },
            "макс здоровье" => stats with { Health = Scale(stats.Health) },
            "скорость атаки" => stats with { AttackSpeed = checked((int)decimal.Ceiling(Scale(stats.AttackSpeed))) },
            "критический шанс" => stats with { CritChance = Math.Min(1m, stats.CritChance + amount / 100m) },
            "критический урон" => stats with { CritDamage = Scale(stats.CritDamage) },
            "восстановление здоровья" => stats with { HealthRegen = checked((int)decimal.Ceiling(Scale(stats.HealthRegen))) },
            "сопрот магии" => stats with { MagicResist = checked((int)decimal.Ceiling(Scale(stats.MagicResist))) },
            "физ броня" => stats with { Armor = checked((int)decimal.Ceiling(Scale(stats.Armor))) },
            "шанс уворота" => stats with { Dodge = Math.Min(1m, stats.Dodge + amount / 100m) },
            _ => stats
        };
    }
}
