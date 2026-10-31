using System;
using System.Text.Json.Serialization;
using AncientServer.Models;

namespace AncientServer.Models.DTOs
{
    /// <summary>
    /// H03: ограниченное представление собственного экземпляра героя.
    ///
    /// Ответ содержит только данные экземпляра (ai-memory/HERO-OWNERSHIP.md §4, §9):
    /// ID экземпляра, ссылку на шаблон и версию набора контента, уровень, звёзды и момент
    /// выдачи. Владелец (<see cref="PlayerHero.PlayerId"/>) намеренно не отдаётся: клиент
    /// и так знает свой JWT, а чужие идентификаторы ему не нужны (O-2, O-3). Сущность
    /// <see cref="PlayerHero"/> напрямую не сериализуется, поэтому новые внутренние поля
    /// не попадут в ответ случайно.
    ///
    /// Характеристик здесь нет: <see cref="Services.HeroStatsCalculator"/> требует класс
    /// и редкость шаблона, а каталог `heroes` в сервер пока не импортирован (D12 — набор
    /// только в статусе spec; D08 перенёс два класса из четырёх). Подставлять класс и
    /// редкость по догадке нельзя, поэтому H03 их не выдумывает.
    /// </summary>
    public sealed class PlayerHeroDto
    {
        public PlayerHeroDto(
            string id,
            string templateId,
            int templateVersion,
            int level,
            int stars,
            DateTime createdAtUtc)
        {
            Id = id;
            TemplateId = templateId;
            TemplateVersion = templateVersion;
            Level = level;
            Stars = stars;
            CreatedAtUtc = createdAtUtc;
        }

        /// <summary>ID экземпляра: 32 hex, назначается сервером (HERO-OWNERSHIP §4, I-1).</summary>
        [JsonPropertyName("id")]
        public string Id { get; }

        /// <summary>Стабильный ID шаблона `heroes.hero.&lt;slug&gt;` (CONTENT-SCHEMA.md §4).</summary>
        [JsonPropertyName("templateId")]
        public string TemplateId { get; }

        /// <summary>Версия набора `heroes`, из которого взят шаблон при выдаче (CONTENT-SCHEMA.md §5.2).</summary>
        [JsonPropertyName("templateVersion")]
        public int TemplateVersion { get; }

        /// <summary>Уровень экземпляра 1…250 (HERO-OWNERSHIP §6.1).</summary>
        [JsonPropertyName("level")]
        public int Level { get; }

        /// <summary>Число звёзд 1…12 (HERO-OWNERSHIP §6.2).</summary>
        [JsonPropertyName("stars")]
        public int Stars { get; }

        /// <summary>Момент выдачи экземпляра в UTC.</summary>
        [JsonPropertyName("createdAtUtc")]
        public DateTime CreatedAtUtc { get; }

        /// <summary>Проекция строки экземпляра в ограниченный DTO.</summary>
        public static PlayerHeroDto From(PlayerHero hero)
        {
            if (hero is null) throw new ArgumentNullException(nameof(hero));

            return new PlayerHeroDto(
                hero.Id,
                hero.TemplateId,
                hero.TemplateVersion,
                hero.Level,
                hero.Stars,
                hero.CreatedAtUtc);
        }
    }
}
