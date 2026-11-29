using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal sealed record GuildTaskDefinition(string Id, string Name, int Goal, int Donation);
internal sealed record GuildTaskView(string Id, string Name, int Goal, int Donation, int Progress, bool Claimed, DateTime ResetsAtUtc);

internal static class GuildActivity
{
    // Demo values, pending task and reward tables.
    internal static readonly GuildTaskDefinition[] Tasks =
    [
        new("camp", "Уничтожение лагерей", 2, 100),
        new("dungeon", "Уничтожение подземелий", 2, 100)
    ];
    internal const string ClaimScope = "guild.daily";
    internal static string ClaimId(string task, DateTime now) => $"{now:yyyyMMdd}:{task}";

    internal static void Log(AncientGameContext db, string guildId, string category, string text, DateTime now) =>
        db.Add(new GuildEvent { GuildId = guildId, Category = category, Text = text, OccurredAtUtc = now });

    internal static decimal BasePower(PlayerHero hero)
    {
        var template = HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
        var heroClass = template?.HeroClass switch
        {
            "Воитель" => HeroClass.Warrior,
            "Охотник" => HeroClass.Hunter,
            "Чародей" => HeroClass.Sorcerer,
            "Целитель" => HeroClass.Healer,
            _ => (HeroClass)0
        };
        return template is not null && Enum.IsDefined(heroClass)
            ? HeroStatsCalculator.Calculate(heroClass, (HeroRarity)template.Rarity, hero.Level, hero.Stars).Power
            : 0;
    }

    internal static async Task<GuildTaskView> TaskAsync(AncientGameContext db, GuildMembership member,
        GuildTaskDefinition task, DateTime now, CancellationToken ct)
    {
        var joined = member.JoinedAtUtc ?? DateTime.UnixEpoch;
        var from = joined > now.Date ? joined : now.Date;
        var until = now.Date.AddDays(1);
        int progress = await db.Set<Battle>().CountAsync(b => b.PlayerId == member.PlayerId && b.Kind == task.Id &&
            b.ProfileId == Combat.WorldCombatProfile.Id && !b.Active && !b.Cancelled && b.StartedAtUtc >= joined &&
            b.FinishedAtUtc >= from && b.FinishedAtUtc < until && b.FinalResultJson != null &&
            EF.Functions.JsonContains(b.FinalResultJson, "{\"Outcome\":1}"), ct);
        bool claimed = await db.CommandReceipts.AnyAsync(x => x.OwnerId == member.PlayerId && x.Scope == ClaimScope &&
            x.CommandId == ClaimId(task.Id, now), ct);
        return new(task.Id, task.Name, task.Goal, task.Donation, Math.Min(progress, task.Goal), claimed, until);
    }
}
