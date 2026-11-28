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
    public class PromoController : ControllerBase
    {
        // Временный запрет административных операций (создание, список, деактивация)
        // до реализации настоящего административного доступа в задаче O01.
        // Флаг не читается из конфигурации и не переключается во время работы:
        // чтобы вернуть операции, нужна правка кода и повторная сборка.
        private readonly HashSet<string> _adminPlayerIds;
        private bool AdminOperationsAvailable => ControllerContext.HttpContext?.User.Identity?.IsAuthenticated == true &&
            _adminPlayerIds.Contains(GetPlayerIdFromToken() ?? "");

        private readonly AncientGameContext _context;

        public PromoController(AncientGameContext context, IConfiguration? configuration = null)
        {
            _adminPlayerIds = (configuration?.GetSection("AdminPlayerIds").Get<string[]>() ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
            _context = context;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        /// <summary>
        /// Единый отказ для административных операций, закрытых до задачи O01.
        /// Возвращается до любого обращения к БД.
        /// </summary>
        private IActionResult AdminOperationsUnavailable()
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "Административные операции с промокодами временно недоступны"
            });
        }

        /// <summary>
        /// Активировать промокод.
        /// Награда проверяется до любых изменений состояния (S08): при отрицательной
        /// награде или некорректных данных прогрессии возвращается 400, а баланс игрока
        /// и использование промокода остаются прежними.
        /// S16: проверка лимита и предыдущего использования, начисление награды и запись
        /// использования идут в одной транзакции под блокировкой строк промокода и игрока,
        /// поэтому одновременные активации не удваивают награду и не превышают MaxUses.
        /// </summary>
        [Authorize]
        [HttpPost("activate")]
        public async Task<IActionResult> Activate([FromBody] ActivatePromoRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Code))
                return BadRequest(new { error = "Код обязателен" });

            return await ActivateAtomicAsync(request.Code.Trim().ToUpper(), GetPlayerIdFromToken());
        }

        /// <summary>
        /// S16: атомарная активация промокода.
        /// Предварительные проверки идут без блокировки и дают прежние ранние ответы
        /// (404/400/401), ничего не меняя. Окончательное решение принимается повторно
        /// после блокировки строк промокода и игрока — по данным, прочитанным заново.
        /// </summary>
        internal async Task<IActionResult> ActivateAtomicAsync(string code, string? playerId)
        {
            // Чтение без отслеживания: результат нужен только для ранних ответов
            // и для Id строки, которую предстоит заблокировать.
            var promo = await _context.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code);
            if (promo == null)
                return NotFound(new { error = "Промокод не найден" });

            if (!promo.IsActive)
                return BadRequest(new { error = "Промокод неактивен" });

            if (promo.ExpiresAt.HasValue && DateTime.UtcNow > promo.ExpiresAt.Value)
                return BadRequest(new { error = "Срок действия промокода истёк" });

            if (promo.MaxUses > 0 && promo.CurrentUses >= promo.MaxUses)
                return BadRequest(new { error = "Лимит использований промокода исчерпан" });

            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var knownPlayer = await _context.Players.AsNoTracking().FirstOrDefaultAsync(p => p.Id == playerId);
            if (knownPlayer == null) return NotFound(new { error = "Игрок не найден" });

            if (promo.UsedByPlayerIds.Contains(knownPlayer.Id))
                return BadRequest(new { error = "Вы уже активировали этот промокод" });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Порядок блокировок фиксирован: сначала промокод, затем игрок. Строка промокода
            // сериализует всех, кто активирует этот код, поэтому проверки лимита и списка
            // использовавших идут по актуальным данным; строка игрока защищает его баланс
            // при одновременной активации разных кодов. Блокировки действуют для всех
            // экземпляров сервера, в отличие от lock в памяти процесса.
            await GatheringLock.LockPromoCodeAsync(_context, promo.Id);
            await GatheringLock.LockPlayerAsync(_context, playerId);

            // Под блокировкой сущности читаются заново, а не берётся копия, прочитанная
            // до ожидания блокировки: иначе второй запрос увидел бы пустой список
            // использовавших и начислил награду повторно.
            var lockedPromo = await _context.PromoCodes.FirstOrDefaultAsync(p => p.Id == promo.Id);
            if (lockedPromo == null) return NotFound(new { error = "Промокод не найден" });

            var player = await _context.Players.FirstOrDefaultAsync(p => p.Id == playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (!lockedPromo.IsActive)
                return BadRequest(new { error = "Промокод неактивен" });

            if (lockedPromo.ExpiresAt.HasValue && DateTime.UtcNow > lockedPromo.ExpiresAt.Value)
                return BadRequest(new { error = "Срок действия промокода истёк" });

            if (lockedPromo.MaxUses > 0 && lockedPromo.CurrentUses >= lockedPromo.MaxUses)
                return BadRequest(new { error = "Лимит использований промокода исчерпан" });

            if (lockedPromo.UsedByPlayerIds.Contains(player.Id))
                return BadRequest(new { error = "Вы уже активировали этот промокод" });

            // Награда проверяется и опыт считается до любых изменений состояния:
            // при некорректной награде не меняются ни баланс игрока, ни использование промокода.
            var (gain, rewardError) = CalculateReward(player, lockedPromo);
            if (gain == null)
                return BadRequest(new { error = rewardError });

            var experienceGain = gain.Value;

            int platinumAfter, spiritAfter;
            try
            {
                platinumAfter = RewardBalance.Add(player.Platinum, lockedPromo.RewardPlatinum);
                spiritAfter = RewardBalance.Add(player.SpiritEnergy, lockedPromo.RewardSpiritEnergy);
            }
            catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
            {
                return BadRequest(new { error = "Награда не помещается в допустимый баланс" });
            }

            // Начисление награды
            player.Platinum = platinumAfter;
            player.SpiritEnergy = spiritAfter;
            player.Experience = experienceGain.Experience;
            player.Level = experienceGain.Level;

            // Запись использования — в той же транзакции, что и награда: сбой сохранения
            // откатывает обе стороны.
            lockedPromo.UsedByPlayerIds.Add(player.Id);
            lockedPromo.CurrentUses++;

            _context.Entry(lockedPromo).Property(p => p.UsedByPlayerIds).IsModified = true;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = "Промокод активирован!",
                reward = new
                {
                    platinum = lockedPromo.RewardPlatinum,
                    spiritEnergy = lockedPromo.RewardSpiritEnergy,
                    experience = lockedPromo.RewardExperience,
                    newLevel = player.Level,
                    levelsGained = experienceGain.LevelsGained
                }
            });
        }

        /// <summary>
        /// Проверить награду промокода и посчитать прогрессию до любых изменений состояния (задача S08).
        /// Чистая функция: <paramref name="player"/> и <paramref name="promo"/> не изменяются,
        /// БД не читается и не пишется, поэтому некорректная награда не может
        /// списать использование промокода или изменить баланс.
        /// </summary>
        /// <returns>
        /// Пару «результат прогрессии, текст ошибки»: при некорректной награде результат null.
        /// </returns>
        private static (ExperienceGain? Gain, string? Error) CalculateReward(Player player, PromoCode promo)
        {
            if (promo.RewardPlatinum < 0)
                return (null, "Награда промокода: платина не может быть отрицательной");

            if (promo.RewardSpiritEnergy < 0)
                return (null, "Награда промокода: духовная энергия не может быть отрицательной");

            if (promo.RewardExperience < 0)
                return (null, "Награда промокода: опыт не может быть отрицательным");

            try
            {
                var gain = ExperienceProgression.GrantExperience(
                    player.Level, player.Experience, promo.RewardExperience);

                return (gain, null);
            }
            catch (ArgumentOutOfRangeException)
            {
                return (null, "Некорректные данные прогрессии игрока");
            }
            catch (OverflowException)
            {
                return (null, "Слишком большая награда опыта");
            }
        }

        /// <summary>
        /// [АДМИН] Создать новый промокод.
        /// Временно закрыто: 403 до обращения к БД (до задачи O01).
        /// </summary>
        [Authorize(Policy = "GameAdmin")]
        [HttpPost("create")]
        public async Task<IActionResult> Create([FromBody] CreatePromoRequest request)
        {
            if (!AdminOperationsAvailable)
                return AdminOperationsUnavailable();

            if (request == null || string.IsNullOrWhiteSpace(request.Code))
                return BadRequest(new { error = "Код обязателен" });

            if (request.RewardPlatinum < 0 || request.RewardSpiritEnergy < 0 || request.RewardExperience < 0 || request.MaxUses < -1)
                return BadRequest(new { error = "Награды должны быть неотрицательными; лимит — неотрицательным либо -1" });
            var code = request.Code.Trim().ToUpperInvariant();

            if (code.Length < 3 || code.Length > 50)
                return BadRequest(new { error = "Код должен быть от 3 до 50 символов" });

            var existing = await _context.PromoCodes.FirstOrDefaultAsync(p => p.Code == code);
            if (existing != null)
                return BadRequest(new { error = "Промокод с таким кодом уже существует" });

            var promo = new PromoCode
            {
                Code = code,
                Description = request.Description?.Trim() ?? string.Empty,
                RewardPlatinum = request.RewardPlatinum,
                RewardSpiritEnergy = request.RewardSpiritEnergy,
                RewardExperience = request.RewardExperience,
                MaxUses = request.MaxUses,
                ExpiresAt = request.ExpiresAt,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.PromoCodes.Add(promo);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                promoId = promo.Id,
                code = promo.Code,
                message = "Промокод создан"
            });
        }

        /// <summary>
        /// [АДМИН] Список всех промокодов.
        /// Временно закрыто: 403 до обращения к БД (до задачи O01).
        /// </summary>
        [Authorize(Policy = "GameAdmin")]
        [HttpGet("list")]
        public async Task<IActionResult> List()
        {
            if (!AdminOperationsAvailable)
                return AdminOperationsUnavailable();

            var promos = await _context.PromoCodes
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            return Ok(promos.Select(p => new
            {
                p.Id,
                p.Code,
                p.Description,
                p.RewardPlatinum,
                p.RewardSpiritEnergy,
                p.RewardExperience,
                p.MaxUses,
                p.CurrentUses,
                p.ExpiresAt,
                p.IsActive,
                p.CreatedAt
            }));
        }

        /// <summary>
        /// [АДМИН] Деактивировать промокод.
        /// Временно закрыто: 403 до обращения к БД (до задачи O01).
        /// </summary>
        [Authorize(Policy = "GameAdmin")]
        [HttpPost("{promoId}/deactivate")]
        public async Task<IActionResult> Deactivate(string promoId)
        {
            if (!AdminOperationsAvailable)
                return AdminOperationsUnavailable();

            var promo = await _context.PromoCodes.FindAsync(promoId);
            if (promo == null) return NotFound(new { error = "Промокод не найден" });

            promo.IsActive = false;
            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "Промокод деактивирован" });
        }
    }
}
