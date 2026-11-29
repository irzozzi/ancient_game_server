namespace AncientServer.Models;

public sealed class GameAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Login { get; set; } = "";
    public string LoginKey { get; set; } = "";
    public string PasswordHash { get; set; } = "";
}

public sealed class CampaignClear
{
    public string PlayerId { get; set; } = "";
    public string StageId { get; set; } = "";
    public string BattleId { get; set; } = "";
    public DateTime ClearedAtUtc { get; set; }
}

public sealed class GuildEvent
{
    public long Id { get; set; }
    public string GuildId { get; set; } = "";
    public string Category { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime OccurredAtUtc { get; set; }
}
