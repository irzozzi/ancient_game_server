using AncientServer.Data;
using AncientServer.Models.DTOs;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Controllers
{
    /// <summary>
    /// H03: чтение экземпляров героев текущего игрока.
    ///
    /// Чтение и повышение уровня собственных героев. Призыв/выдача — отдельная задача (Q9).
    /// Владелец берётся исключительно из JWT-claims (`playerId`), как в
    /// <see cref="ProfileController"/>; параметра `playerId` в маршруте, query или теле нет,
    /// поэтому подменить владельца запросом невозможно (HERO-OWNERSHIP §5 O-2).
    ///
    /// Чужой экземпляр неотличим от несуществующего: оба дают 404 с одним и тем же телом,
    /// без признака владения (O-3, §10 E6). <see cref="AuthorizeAttribute"/> на контроллере
    /// закрывает все маршруты до выполнения действия, а проверка claim ниже не позволяет
    /// пройти при токене без владельца.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class HeroesController : ControllerBase
    {
        private readonly AncientGameContext _context;

        public HeroesController(AncientGameContext context)
        {
            _context = context;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        /// <summary>
        /// Список собственных экземпляров героев: новые первыми, без чужих строк.
        /// Пустая коллекция — нормальный ответ игрока без героев (не 404).
        /// </summary>
        [HttpGet("my")]
        public async Task<IActionResult> GetMyHeroes()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var heroes = await PlayerHeroOwnership.ListOwnedAsync(_context, playerId);
            var dtos = heroes.Select(PlayerHeroDto.From).ToList();

            return Ok(new { heroes = dtos });
        }

        /// <summary>
        /// Один собственный экземпляр по его ID. Для чужого и несуществующего ID ответ
        /// одинаков — 404 «Герой не найден», чтобы не раскрывать чужие экземпляры.
        /// </summary>
        [HttpGet("{heroId}")]
        public async Task<IActionResult> GetMyHero(string heroId)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var hero = await PlayerHeroOwnership.FindOwnedAsync(_context, playerId, heroId);
            if (hero == null)
                return NotFound(new { error = "Герой не найден" });

            return Ok(PlayerHeroDto.From(hero));
        }

        /// <summary>
        /// H04: повысить уровень собственного героя на один за осколки и значки.
        ///
        /// Владелец — только из JWT-claim `playerId` (O-2). Чужой герой даёт тот же 404,
        /// что и несуществующий (O-3, E6). Стоимость берётся из книги
        /// `Рост персонажа и звезд` (см. <see cref="HeroLevelUpCost"/>), опыт игрока не
        /// начисляется и не тратится: герой растёт ресурсами, а не XP.
        ///
        /// Коды отказа в теле: `EXPECTED_LEVEL_INVALID` (400), `LEVEL_MISMATCH` (409,
        /// повтор или параллельный запрос), `LEVEL_COST_UNRESOLVED` (409, неизвестная версия шаблона), `INSUFFICIENT_RESOURCES` (409).
        /// </summary>
        [HttpPost("{heroId}/level-up")]
        public async Task<IActionResult> LevelUp(string heroId, [FromBody] HeroLevelUpRequest? request)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var outcome = await HeroLevelUp.ExecuteAsync(
                _context, playerId, heroId, request?.ExpectedLevel);

            switch (outcome.Status)
            {
                case HeroLevelUpStatus.Success:
                    var cost = outcome.Cost!.Value;
                    return Ok(new
                    {
                        hero = PlayerHeroDto.From(outcome.Hero!),
                        cost = new
                        {
                            shardTier = cost.ShardTier,
                            shards = cost.Shards,
                            badges = cost.Badges,
                            fragments = cost.Fragments,
                            provisional = cost.IsProvisional
                        }
                    });

                case HeroLevelUpStatus.PlayerNotFound:
                    return NotFound(new { error = "Игрок не найден" });

                case HeroLevelUpStatus.HeroNotFound:
                    return NotFound(new { error = "Герой не найден" });

                case HeroLevelUpStatus.ExpectedLevelInvalid:
                    return BadRequest(new
                    {
                        error = "Укажите ожидаемый уровень героя (expectedLevel)",
                        code = HeroLevelUpErrorCodes.ExpectedLevelInvalid
                    });

                case HeroLevelUpStatus.LevelMismatch:
                    return Conflict(new
                    {
                        error = "Уровень героя изменился. Обновите данные и повторите.",
                        code = HeroLevelUpErrorCodes.LevelMismatch,
                        currentLevel = outcome.CurrentLevel
                    });

                case HeroLevelUpStatus.MaxLevelReached:
                    return Conflict(new { error = "Достигнут максимальный уровень героя", code = "MAX_LEVEL_REACHED" });

                case HeroLevelUpStatus.BattleActive:
                    return Conflict(new { code = "BATTLE_ACTIVE" });

                case HeroLevelUpStatus.CostUnresolved:
                    return Conflict(new
                    {
                        error = "Стоимость следующего уровня не подтверждена источником",
                        code = HeroLevelUpErrorCodes.LevelCostUnresolved
                    });

                case HeroLevelUpStatus.InsufficientResources:
                    var required = outcome.Cost!.Value;
                    return Conflict(new
                    {
                        error = "Недостаточно ресурсов",
                        code = HeroLevelUpErrorCodes.InsufficientResources,
                        required = new
                        {
                            shardTier = required.ShardTier,
                            shards = required.Shards,
                            badges = required.Badges,
                            fragments = required.Fragments,
                            provisional = required.IsProvisional
                        },
                        available = new
                        {
                            shards = outcome.AvailableShards,
                            badges = outcome.AvailableBadges,
                            fragments = outcome.AvailableFragments
                        }
                    });

                default:
                    throw new InvalidOperationException($"Неизвестный исход развития героя: {outcome.Status}.");
            }
        }
    }
}
