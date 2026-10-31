using System;
using System.Collections.Generic;

namespace AncientServer.Models
{
    public class PromoCode
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Code { get; set; } = string.Empty; // например, "WELCOME2026"
        public string Description { get; set; } = string.Empty;
        public int RewardPlatinum { get; set; } = 0;
        public int RewardSpiritEnergy { get; set; } = 0;
        public int RewardExperience { get; set; } = 0;
        public int MaxUses { get; set; } = -1; // -1 = без ограничений
        public int CurrentUses { get; set; } = 0;
        public DateTime? ExpiresAt { get; set; } // null = бессрочный
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public List<string> UsedByPlayerIds { get; set; } = new();
    }
}