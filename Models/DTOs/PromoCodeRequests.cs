namespace AncientServer.Models.DTOs
{
    public class ActivatePromoRequest
    {
        public string Code { get; set; } = string.Empty;
    }

    public class CreatePromoRequest
    {
        public string Code { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int RewardPlatinum { get; set; } = 0;
        public int RewardSpiritEnergy { get; set; } = 0;
        public int RewardExperience { get; set; } = 0;
        public int MaxUses { get; set; } = -1;
        public DateTime? ExpiresAt { get; set; }
    }
}