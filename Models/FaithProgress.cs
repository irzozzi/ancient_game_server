namespace AncientServer.Models;

// Provisional idle-faith rules; independent of currency production buffers.
public sealed class FaithProgress
{
    public string OwnerId { get; set; } = "";
    public int Followers { get; set; }
    public decimal Buffer { get; set; }
    public decimal PerHour { get; set; } = 1m;
    public int BufferCapacity { get; set; } = 1000;
    public DateTime AccruedAtUtc { get; set; }
    public string BalanceVersion { get; set; } = "faith.provisional.v1";
}
