namespace AncientServer.Models;

public sealed class WebSession
{
    public string TokenHash { get; set; } = "";
    public string? AccountId { get; set; }
    public string? PlayerId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}
