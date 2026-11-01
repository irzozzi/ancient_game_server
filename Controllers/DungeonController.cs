using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Models.DTOs;
using AncientServer.Services;

namespace AncientServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DungeonController : ControllerBase
    {
        private readonly AncientGameContext _context;
        private static readonly Random _rand = new Random();

        public DungeonController(AncientGameContext context)
        {
            _context = context;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        /// <summary>
        /// Войти в подземелье. Награда — один раз в сутки на игрока, обновление
        /// с началом новых суток UTC (источник: «логика мира.docx», §3.4).
        /// </summary>
        [Authorize]
        [HttpPost("{dungeonId}/enter")]
        public Task<IActionResult> EnterDungeon(string dungeonId)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Task.FromResult<IActionResult>(Unauthorized(new { error = "Токен не содержит playerId" }));

            return Task.FromResult<IActionResult>(StatusCode(410, new { code = "LEGACY_COMBAT_DISABLED", use = "/api/combat" }));
        }

        /// <summary>
        /// S15: атомарный допуск и награда. Проверка суточного лимита, начисление и отметка
        /// о прохождении идут в одной транзакции под блокировкой строки игрока, поэтому два
        /// одновременных запроса одного игрока не могут оба получить награду. Город не
        /// блокируется: прохождения разных игроков не пересекаются ни по строкам, ни по
        /// состоянию — подземелье в JSONB при прохождении больше не изменяется.
        /// </summary>
        internal async Task<IActionResult> EnterDungeonAtomicAsync(string playerId, string dungeonId)
        {
            // Поиск города — подсказка, какое подземелье проверять; атомарность начинается
            // с транзакции ниже, а сущности под блокировкой читаются заново.
            var cityId = await DungeonCooldown.FindCityIdByDungeonAsync(_context, dungeonId);
            if (cityId == null)
                return NotFound(new { error = "Подземелье не найдено" });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Единственная блокировка — строка игрока: она сериализует только запросы
            // этого игрока и действует для всех экземпляров сервера, в отличие от lock в памяти.
            // Порядок «сначала город, затем игрок» из S13/S14 не нарушен: город здесь не берётся.
            await GatheringLock.LockPlayerAsync(_context, playerId);

            // Под блокировкой сущности читаются заново, чтобы проверка шла по актуальным данным.
            var player = await _context.Players.FirstOrDefaultAsync(p => p.Id == playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            var city = await _context.Cities.FirstOrDefaultAsync(c => c.Id == cityId.Value);
            var dungeon = city?.Dungeons.FirstOrDefault(d => d.Id == dungeonId);
            if (city == null || dungeon == null)
                return NotFound(new { error = "Подземелье не найдено" });

            if (player.CityId != city.Id)
                return BadRequest(new { error = "Вы находитесь не в том городе" });

            var nowUtc = DateTime.UtcNow;
            var today = DungeonCooldown.CurrentDayUtc(nowUtc);

            // Проверка: этот игрок уже проходил это подземелье в текущие сутки
            var completedToday = await _context.DungeonCompletions.AnyAsync(c =>
                c.PlayerId == playerId && c.DungeonId == dungeonId && c.CompletedOn == today);

            if (completedToday)
            {
                var availableAt = DungeonCooldown.NextDayStartUtc(nowUtc);
                return BadRequest(new
                {
                    error = "Подземелье уже пройдено. Ожидайте обновления.",
                    availableAt,
                    hoursLeft = DungeonCooldown.HoursUntil(nowUtc, availableAt)
                });
            }

            // Проверка: хватает ли уровня
            if (player.Level < dungeon.MinPlayerLevel)
            {
                return BadRequest(new
                {
                    error = $"Требуется уровень {dungeon.MinPlayerLevel}. Ваш уровень: {player.Level}",
                    requiredLevel = dungeon.MinPlayerLevel,
                    currentLevel = player.Level
                });
            }

            // Награды
            ExperienceGain gain;
            int expReward = dungeon.RewardExp;
            int platinumReward, spiritReward, platinumAfter, spiritAfter;
            try
            {
                platinumReward = _rand.Next(dungeon.RewardMinPlatinum, checked(dungeon.RewardMaxPlatinum + 1));
                spiritReward = _rand.Next(dungeon.RewardMinSpirit, checked(dungeon.RewardMaxSpirit + 1));
                gain = ExperienceProgression.GrantExperience(player.Level, player.Experience, expReward);
                platinumAfter = RewardBalance.Add(player.Platinum, platinumReward);
                spiritAfter = RewardBalance.Add(player.SpiritEnergy, spiritReward);
            }
            catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
            {
                return BadRequest(new { error = "Награда подземелья или баланс настроены некорректно" });
            }

            // Начисление: уровень и остаток опыта считает служба (S05). Расчёт идёт
            // до применения наград, поэтому при некорректной награде игрок не получает
            // частичного начисления — исключение возникает раньше первой записи.

            player.Level = gain.Level;
            player.Experience = gain.Experience;
            player.Platinum = platinumAfter;
            player.SpiritEnergy = spiritAfter;

            // Отметка о прохождении — в той же транзакции, что и награда: сбой сохранения
            // откатывает обе стороны, повторная награда за те же сутки невозможна.
            _context.DungeonCompletions.Add(new DungeonCompletion
            {
                PlayerId = playerId,
                DungeonId = dungeonId,
                CompletedOn = today,
                CompletedAtUtc = nowUtc
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var nextAvailableAt = DungeonCooldown.NextDayStartUtc(nowUtc);

            return Ok(new
            {
                success = true,
                message = $"Подземелье пройдено! Тип: {dungeon.DungeonType}",
                dungeon = new
                {
                    dungeon.Id,
                    dungeon.DungeonType,
                    dungeon.Level,
                    nextAvailableAt
                },
                reward = new
                {
                    exp = expReward,
                    platinum = platinumReward,
                    spiritEnergy = spiritReward,
                    newLevel = player.Level,
                    levelsGained = gain.LevelsGained,
                    currentExperience = player.Experience,
                    experienceToNextLevel = gain.ExperienceToNextLevel
                }
            });
        }

        /// <summary>
        /// Получить список подземелий в городе игрока.
        /// </summary>
        [Authorize]
        [HttpGet("my")]
        public async Task<IActionResult> GetMyDungeons()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (player.CityId == -1)
                return BadRequest(new { error = "Вы ещё не заселились в город" });

            var city = await _context.Cities.FindAsync(player.CityId);
            if (city == null) return NotFound(new { error = "Город не найден" });

            var nowUtc = DateTime.UtcNow;
            var today = DungeonCooldown.CurrentDayUtc(nowUtc);
            var nextAvailableAt = DungeonCooldown.NextDayStartUtc(nowUtc);

            // S15: доступность считается по прохождениям этого игрока за текущие сутки,
            // а не по общему полю подземелья: чужой проход не закрывает подземелье.
            var completedToday = await _context.DungeonCompletions
                .Where(c => c.PlayerId == playerId && c.CompletedOn == today)
                .Select(c => c.DungeonId)
                .ToListAsync();
            var completed = new HashSet<string>(completedToday, StringComparer.Ordinal);

            var dungeons = city.Dungeons.Select(d =>
            {
                var isAvailable = !completed.Contains(d.Id);
                var hoursLeft = isAvailable ? 0 : DungeonCooldown.HoursUntil(nowUtc, nextAvailableAt);
                var canEnter = isAvailable && player.Level >= d.MinPlayerLevel;

                return new
                {
                    d.Id,
                    d.DungeonType,
                    d.Level,
                    d.LocalX,
                    d.LocalZ,
                    d.MinPlayerLevel,
                    IsAvailable = isAvailable,
                    CanEnter = canEnter,
                    HoursLeft = hoursLeft,
                    NextAvailableAt = nextAvailableAt,
                    Rewards = new
                    {
                        exp = d.RewardExp,
                        platinumMin = d.RewardMinPlatinum,
                        platinumMax = d.RewardMaxPlatinum,
                        spiritMin = d.RewardMinSpirit,
                        spiritMax = d.RewardMaxSpirit
                    }
                };
            });

            return Ok(new
            {
                cityId = city.Id,
                cityName = city.Name,
                playerLevel = player.Level,
                dungeons
            });
        }
    }
}
