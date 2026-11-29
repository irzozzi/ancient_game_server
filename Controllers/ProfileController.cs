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
    public class ProfileController : ControllerBase
    {
        private readonly AncientGameContext _context;

        public ProfileController(AncientGameContext context)
        {
            _context = context;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        // GET: api/profile/me — свой профиль (только с токеном)
        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetMyProfile()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            var heroes = await _context.PlayerHeroes.AsNoTracking().Where(x => x.PlayerId == player.Id).ToListAsync();
            var continent = await _context.Continents.AsNoTracking().Where(x => x.Id == player.ContinentId)
                .Select(x => x.Name).SingleOrDefaultAsync();
            var guild = await (from member in _context.Set<GuildMembership>()
                join entry in _context.Set<Guild>() on member.GuildId equals entry.Id
                where member.PlayerId == player.Id select entry.Name).SingleOrDefaultAsync();
            var wins = await _context.Set<Battle>().CountAsync(b => b.PlayerId == player.Id && !b.Active && !b.Cancelled &&
                b.ProfileId != "dev.combat.v1" && b.FinalResultJson != null &&
                EF.Functions.JsonContains(b.FinalResultJson, "{\"Outcome\":1}"));

            return Ok(new
            {
                player.Id,
                player.Username,
                player.Level,
                player.Experience,
                player.Platinum,
                player.SpiritEnergy,
                player.AvatarUrl,
                player.Description,
                player.Language,
                player.NotificationsEnabled,
                player.CreatedAt,
                player.LastLogin,
                player.CityId,
                player.ContinentId,
                player.DonationCoins,
                basePower = decimal.Round(heroes.Sum(GuildActivity.BasePower)),
                victories = wins,
                continent,
                guild
            });
        }

        // GET: api/profile/{playerId}/public — публичный профиль другого игрока
        [HttpGet("{playerId}/public")]
        public async Task<IActionResult> GetPublicProfile(string playerId)
        {
            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            var continent = player.ContinentId.HasValue
                ? await _context.Continents.FindAsync(player.ContinentId.Value)
                : null;

            return Ok(new
            {
                player.Id,
                player.Username,
                player.Level,
                player.AvatarUrl,
                player.Description,
                Continent = continent?.Name ?? "Не выбран",
                player.CreatedAt
            });
        }

        // PUT: api/profile — обновить свой профиль (только с токеном)
        [Authorize]
        [HttpPut]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
        {
            if (request == null)
                return BadRequest(new { error = "Неверный запрос" });

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            // Валидация
            if (request.AvatarUrl != null)
            {
                if (request.AvatarUrl.Length > 500)
                    return BadRequest(new { error = "Ссылка на аватар слишком длинная" });
                player.AvatarUrl = request.AvatarUrl.Trim();
            }

            if (request.Description != null)
            {
                if (request.Description.Length > 1000)
                    return BadRequest(new { error = "Описание не должно превышать 1000 символов" });
                player.Description = request.Description.Trim();
            }

            if (request.Language != null)
            {
                var allowed = new[] { "ru", "en" };
                if (!allowed.Contains(request.Language))
                    return BadRequest(new { error = "Недопустимый язык. Доступны: ru, en" });
                player.Language = request.Language;
            }

            if (request.NotificationsEnabled.HasValue)
            {
                player.NotificationsEnabled = request.NotificationsEnabled.Value;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                message = "Профиль обновлён",
                profile = new
                {
                    player.AvatarUrl,
                    player.Description,
                    player.Language,
                    player.NotificationsEnabled
                }
            });
        }

        // ========== УДАЛЕНИЕ ПЕРСОНАЖА ==========

        /// <summary>
        /// Запросить удаление аккаунта. Удаление произойдёт через 7 дней.
        /// </summary>
        [Authorize]
        [HttpPost("delete-request")]
        public async Task<IActionResult> RequestDeletion()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (player.PendingDeletion)
                return BadRequest(new { error = "Удаление уже запрошено", scheduledAt = player.DeletionScheduledAt });

            player.PendingDeletion = true;
            player.DeletionRequestedAt = DateTime.UtcNow;
            player.DeletionScheduledAt = DateTime.UtcNow.AddDays(7);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                message = "Запрос на удаление принят. Аккаунт будет удалён через 7 дней. Вы можете отменить удаление в любой момент до этого срока.",
                scheduledAt = player.DeletionScheduledAt
            });
        }

        /// <summary>
        /// Отменить запрос на удаление аккаунта.
        /// </summary>
        [Authorize]
        [HttpPost("delete-cancel")]
        public async Task<IActionResult> CancelDeletion()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (!player.PendingDeletion)
                return BadRequest(new { error = "Удаление не было запрошено" });

            player.PendingDeletion = false;
            player.DeletionRequestedAt = null;
            player.DeletionScheduledAt = null;

            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "Удаление отменено. Добро пожаловать обратно!" });
        }

        /// <summary>
        /// Узнать статус удаления.
        /// </summary>
        [Authorize]
        [HttpGet("delete-status")]
        public async Task<IActionResult> GetDeletionStatus()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (!player.PendingDeletion)
                return Ok(new { pending = false });

            var daysLeft = player.DeletionScheduledAt.HasValue
                ? (int)Math.Ceiling((player.DeletionScheduledAt.Value - DateTime.UtcNow).TotalDays)
                : 0;

            return Ok(new
            {
                pending = true,
                requestedAt = player.DeletionRequestedAt,
                scheduledAt = player.DeletionScheduledAt,
                daysLeft = Math.Max(0, daysLeft)
            });
        }
    }
}