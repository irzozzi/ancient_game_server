using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using AncientServer.Data;
using AncientServer.Models.DTOs;
using System.Text.RegularExpressions;

namespace AncientServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AccountController : ControllerBase
    {
        private readonly AncientGameContext _context;
        private readonly bool _development;

        public AccountController(AncientGameContext context, IHostEnvironment? environment = null)
        {
            _context = context;
            _development = environment?.IsDevelopment() == true;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        private static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Length > 255)
                return false;
            // Простая проверка
            var pattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";
            return Regex.IsMatch(email, pattern);
        }

        private static string GenerateToken()
        {
            return Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// Привязать email. Возвращает токен подтверждения (в реальном проекте — отправляется на почту).
        /// </summary>
        [Authorize]
        [HttpPost("email/attach")]
        public async Task<IActionResult> AttachEmail([FromBody] AttachEmailRequest request)
        {
            if (!_development) return StatusCode(503, new { code = "EMAIL_DELIVERY_NOT_CONFIGURED" });
            if (request == null || !IsValidEmail(request.Email))
                return BadRequest(new { error = "Некорректный email" });

            var email = request.Email.Trim().ToLowerInvariant();

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            // Проверка: занят ли email другим игроком
            var emailTaken = await _context.Players
                .AnyAsync(p => p.Email == email && p.Id != playerId);
            if (emailTaken)
                return BadRequest(new { error = "Этот email уже привязан к другому аккаунту" });

            var token = GenerateToken();

            player.Email = email;
            player.EmailConfirmed = false;
            player.EmailConfirmationToken = token;
            player.EmailConfirmationExpiresAt = DateTime.UtcNow.AddHours(24);

            await _context.SaveChangesAsync();

            // В реальном проекте здесь отправляем письмо со ссылкой.
            // Пока возвращаем токен в ответе для тестирования и клиента.
            return Ok(new
            {
                success = true,
                message = "Email привязан. Подтвердите его с помощью токена.",
                email = player.Email,
                confirmationToken = token,
                expiresAt = player.EmailConfirmationExpiresAt
            });
        }

        /// <summary>
        /// Подтвердить email по токену.
        /// </summary>
        [Authorize]
        [HttpPost("email/confirm")]
        public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Token))
                return BadRequest(new { error = "Токен обязателен" });

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (string.IsNullOrEmpty(player.Email))
                return BadRequest(new { error = "Email не привязан" });

            if (player.EmailConfirmed)
                return BadRequest(new { error = "Email уже подтверждён" });

            if (player.EmailConfirmationToken != request.Token)
                return BadRequest(new { error = "Неверный токен подтверждения" });

            if (player.EmailConfirmationExpiresAt.HasValue &&
                DateTime.UtcNow > player.EmailConfirmationExpiresAt.Value)
                return BadRequest(new { error = "Срок действия токена истёк. Запросите новый." });

            player.EmailConfirmed = true;
            player.EmailConfirmationToken = null;
            player.EmailConfirmationExpiresAt = null;

            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "Email успешно подтверждён" });
        }

        /// <summary>
        /// Отвязать email.
        /// </summary>
        [Authorize]
        [HttpPost("email/detach")]
        public async Task<IActionResult> DetachEmail()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (string.IsNullOrEmpty(player.Email))
                return BadRequest(new { error = "Email не привязан" });

            player.Email = null;
            player.EmailConfirmed = false;
            player.EmailConfirmationToken = null;
            player.EmailConfirmationExpiresAt = null;

            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "Email отвязан" });
        }

        /// <summary>
        /// Информация о привязке email.
        /// </summary>
        [Authorize]
        [HttpGet("email/status")]
        public async Task<IActionResult> GetEmailStatus()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            return Ok(new
            {
                email = player.Email,
                confirmed = player.EmailConfirmed,
                hasPendingConfirmation = player.EmailConfirmationToken != null
            });
        }
    }
}