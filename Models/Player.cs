using System;

namespace AncientServer.Models
{
    public class Player
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Username { get; set; } = string.Empty;
        public string? AccountId { get; set; }
        public string? CreationCommand { get; set; }
        public string PasswordHash { get; set; } = string.Empty;
        public int? ContinentId { get; set; }
        public float SpawnX { get; set; }
        public float SpawnZ { get; set; }
        public float CurrentX { get; set; }
        public float CurrentZ { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime LastLogin { get; set; }
        public bool IsActive { get; set; }
        public int Level { get; set; } = 1;
        public int Experience { get; set; } = 0;
        public string GuildId { get; set; } = string.Empty;
        public int Platinum { get; set; } = 0;
        public int SpiritEnergy { get; set; } = 0;

        /// <summary>
        /// E02-03: златники (донатные монеты) — один настоящий целочисленный кошелёк игрока.
        /// Это не <see cref="CombatTestWallet"/>: тот хранит тестовые жетоны боя и не является
        /// игровой валютой. Колонка не заполняется задним числом: миграция оставляет у
        /// существующих игроков 0, а стартовые 100 выдаёт только явная команда провижининга.
        /// </summary>
        public int DonationCoins { get; set; } = 0;

        public int CityId { get; set; } = -1;
        public float SettlementLocalX { get; set; }
        public float SettlementLocalZ { get; set; }

        // Настройки профиля
        public string AvatarUrl { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Language { get; set; } = "ru";
        public bool NotificationsEnabled { get; set; } = true;

        // Удаление персонажа
        public bool PendingDeletion { get; set; } = false;
        public DateTime? DeletionRequestedAt { get; set; }
        public DateTime? DeletionScheduledAt { get; set; }

        // Привязка email
        public string? Email { get; set; }
        public bool EmailConfirmed { get; set; } = false;
        public string? EmailConfirmationToken { get; set; }
        public DateTime? EmailConfirmationExpiresAt { get; set; }
    }
}