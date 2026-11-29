using System.Security.Cryptography;
using AncientServer.Services;
using Microsoft.AspNetCore.Mvc;
namespace AncientServer.Controllers;

[ApiController, Route("api/content")]
public sealed class ContentController : ControllerBase
{
    [HttpGet("manifest")]
    public IActionResult Manifest()
    {
        var assembly = typeof(CompletionBalance).Assembly;
        var files = assembly.GetManifestResourceNames().Where(x => x.StartsWith("AncientServer.Content.", StringComparison.Ordinal))
            .OrderBy(x => x, StringComparer.Ordinal).Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                return new { file = name["AncientServer.Content.".Length..], sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() };
            }).ToArray();
        return Ok(new { version = "runtime.20261129", files,
            cities = new { imported = WorldCityContent.Data.Items.Length, source = WorldCityContent.Data.Source, WorldCityContent.Data.Sha256,
                central = "generated provisional names", idPolicy = "continent + source ordinal" },
            heroes = new { templates = HeroContent.Templates.Count, classes = 4, maxLevel = 250, maxStars = 12 },
            estate = new { buildings = EstateContent.Data.Buildings.Length, levels = 35, researchNodes = EstateExtraContent.Data.Research.Length, enabledResearchNodes = EstateExtraContent.Data.Research.Count(x => x.Enabled) },
            adventure = new { AdventureContent.Data.Version, AdventureContent.Data.Source, AdventureContent.Data.Sha256,
                stages = AdventureContent.Data.Stages.Length, AdventureContent.Data.SummonVariant },
            provisional = new { campaignCombat = "campaign.combat.provisional.v1", guildDaily = GuildActivity.Tasks, balance = CompletionBalance.Data, estate = EstateContent.Provisional,
                combat = "world.combat.provisional.v1", activeSkill = "provisional.power-strike.v1",
                cityCapture = "single attacking squad versus up to five available garrison waves, otherwise provisional NPC defenders" } });
    }
}
