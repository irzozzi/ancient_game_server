using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Controllers
{
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AncientGameContext _context;
        private readonly JwtService _jwtService;

        public AuthController(AncientGameContext context, JwtService jwtService)
        {
            _context = context;
            _jwtService = jwtService;
        }

        public class AuthRequest
        {
            public string Username { get; set; } = string.Empty;
            public string Password { get; set; } = string.Empty;
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] AuthRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
                return BadRequest(new { error = "Логин и пароль обязательны" });

            if (request.Username.Length < 3 || request.Username.Length > 20)
                return BadRequest(new { error = "Имя должно быть 3–20 символов" });

            if (System.Text.Encoding.UTF8.GetByteCount(request.Password) > 72)
                return BadRequest(new { error = "Пароль слишком длинный" });

            if (request.Password.Length < 6)
                return BadRequest(new { error = "Пароль должен быть минимум 6 символов" });

            request.Username = request.Username.Trim();
            if (request.Username.Length < 3) return BadRequest(new { error = "Имя слишком короткое" });
            var key = AccountNames.Key(request.Username);
            await using var tx = await _context.Database.BeginTransactionAsync();
            await AccountNames.LockAsync(_context, key);
            if (await _context.Players.AnyAsync(p => p.Username.ToLower() == key) ||
                await _context.Set<GameAccount>().AnyAsync(a => a.LoginKey == key))
                return BadRequest(new { error = "Имя уже занято" });

            var player = new Player
            {
                Username = request.Username.Trim(),
                PasswordHash = PasswordService.HashPassword(request.Password),
                CreatedAt = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow,
                IsActive = true,
                Level = 1,
                Experience = 0,
                Platinum = 0,
                SpiritEnergy = 0
            };

            _context.Players.Add(player);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            var token = _jwtService.GenerateToken(player);

            return Ok(new
            {
                success = true,
                playerId = player.Id,
                username = player.Username,
                token = token,
                message = "Игрок зарегистрирован"
            });
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] AuthRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
                return BadRequest(new { error = "Логин и пароль обязательны" });

            var player = await _context.Players
                .FirstOrDefaultAsync(p => p.Username.ToLower() == request.Username.ToLower());

            if (player == null)
                return Unauthorized(new { error = "Неверный логин или пароль" });

            if (!PasswordService.VerifyPassword(request.Password, player.PasswordHash))
                return Unauthorized(new { error = "Неверный логин или пароль" });

            // Expired deletion requests cannot log in. Physical deletion needs world/guild cleanup.
            if (player.PendingDeletion && player.DeletionScheduledAt.HasValue && DateTime.UtcNow >= player.DeletionScheduledAt.Value)
            {
                return Unauthorized(new { error = "Срок восстановления аккаунта истёк", code = "ACCOUNT_DELETION_PENDING" });
            }

            player.LastLogin = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            var token = _jwtService.GenerateToken(player);

            return Ok(new
            {
                success = true,
                playerId = player.Id,
                username = player.Username,
                token = token,
                message = "Успешный вход",
                pendingDeletion = player.PendingDeletion,
                deletionScheduledAt = player.DeletionScheduledAt
            });
        }
    }
}