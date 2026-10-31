using System.Text.Json.Serialization;

namespace AncientServer.Models.DTOs
{
    /// <summary>
    /// H04: запрос повышения уровня героя на один.
    ///
    /// <see cref="ExpectedLevel"/> обязателен: это уровень, который клиент видел перед запросом.
    /// Если герой уже другого уровня (повтор того же запроса или параллельная операция),
    /// сервер отвечает <c>LEVEL_MISMATCH</c> и ничего не списывает. Владельца в теле нет —
    /// он берётся только из JWT (HERO-OWNERSHIP §5 O-2).
    /// </summary>
    public sealed class HeroLevelUpRequest
    {
        [JsonPropertyName("expectedLevel")]
        public int? ExpectedLevel { get; set; }
    }
}
