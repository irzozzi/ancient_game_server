using System;
using System.Collections.Generic;

namespace AncientServer.Models
{
    public class City
    {
        public const int SettlementCapacity = 30;
        public int Id { get; set; }
        public int ContinentId { get; set; }
        public int Level { get; set; }          // 1..5
        public float CenterX { get; set; }
        public float CenterZ { get; set; }
        public string? CastleOwnerGuildId { get; set; }
        public List<PlayerSettlement> Settlements { get; set; } = new();
        public List<Mine> Mines { get; set; } = new();
        public List<MobCamp> MobCamps { get; set; } = new();
        public List<Dungeon> Dungeons { get; set; } = new();
        public string Name { get; set; } = string.Empty;
        public string Buff { get; set; } = string.Empty;

        /// <summary>
        /// D05: стабильный ID контента («cities.city.&lt;slug&gt;», CONTENT-SCHEMA.md §4) для городов,
        /// пришедших из книги «Города.xlsx». Числовой <see cref="Id"/> остаётся ключом игрового
        /// объекта и импортом не меняется. У городов, созданных генератором мира, значение null:
        /// они не являются контентом и импортом не затрагиваются.
        /// </summary>
        public string? ContentId { get; set; }
    }

    public class PlayerSettlement
    {
        public string PlayerId { get; set; } = string.Empty;
        public float LocalX { get; set; }
        public float LocalZ { get; set; }
        public int Level { get; set; } = 1;
    }

    public class Mine
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Type { get; set; } = "platinum";
        public float LocalX { get; set; }
        public float LocalZ { get; set; }
        public int Amount { get; set; } = 1000;
        public int MaxAmount { get; set; } = 1000;
        public DateTime? RespawnTime { get; set; }
    }

    public class MobCamp
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string MobType { get; set; } = "goblin";
        public int Level { get; set; } = 1;
        public float LocalX { get; set; }
        public float LocalZ { get; set; }
        public bool IsAlive { get; set; } = true;
        public DateTime? RespawnTime { get; set; }
        public int Health { get; set; } = 50;
        public int MaxHealth { get; set; } = 50;
        public int AttackPower { get; set; } = 10;
        public int RewardExp { get; set; } = 50;
        public int RewardMinPlatinum { get; set; } = 10;
        public int RewardMaxPlatinum { get; set; } = 50;
    }

    public class Dungeon
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string DungeonType { get; set; } = "ancient_temple"; // древний храм
        public int Level { get; set; } = 1; // 1-5
        public float LocalX { get; set; }
        public float LocalZ { get; set; }
        // S15: поля оставлены как данные мира, но в допуске не участвуют. Правило из
        // «логика мира.docx» §3.4 — персональный лимит «раз в сутки на игрока» — хранится
        // в таблице DungeonCompletions (PlayerId, DungeonId, CompletedOn), а не здесь.
        public DateTime LastCompletedTime { get; set; } = DateTime.MinValue;
        public int CooldownHours { get; set; } = 24;

        // Награды
        public int RewardExp { get; set; } = 200;
        public int RewardMinPlatinum { get; set; } = 50;
        public int RewardMaxPlatinum { get; set; } = 150;
        public int RewardMinSpirit { get; set; } = 30;
        public int RewardMaxSpirit { get; set; } = 100;

        // Мнимальный левел
        public int MinPlayerLevel { get; set; } = 10;

        public bool IsAvailable => DateTime.UtcNow >= LastCompletedTime.AddHours(CooldownHours);
}
}
