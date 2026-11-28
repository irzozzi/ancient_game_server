namespace AncientServer.Models;

public sealed class EquipmentItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OwnerId { get; set; } = "";
    public string? HeroId { get; set; }
    public string Slot { get; set; } = "";
    public int Level { get; set; } = 1;
    public decimal Attack { get; set; }
    public decimal Health { get; set; }
    public int Armor { get; set; }
    public string BalanceVersion { get; set; } = "equipment.provisional.v1";
}
