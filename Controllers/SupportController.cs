using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Models.DTOs;

namespace AncientServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SupportController : ControllerBase
    {
        private readonly AncientGameContext _context;

        public SupportController(AncientGameContext context)
        {
            _context = context;
        }

        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        /// <summary>
        /// Создать новый тикет в поддержку.
        /// </summary>
        [Authorize]
        [HttpPost("tickets")]
        public async Task<IActionResult> CreateTicket([FromBody] CreateTicketRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Message))
                return BadRequest(new { error = "Тема и сообщение обязательны" });

            if (request.Subject.Length > 200)
                return BadRequest(new { error = "Тема не должна превышать 200 символов" });

            if (request.Message.Length > 5000)
                return BadRequest(new { error = "Сообщение не должно превышать 5000 символов" });

            var allowedCategories = new[] { "bug", "payment", "report", "other" };
            if (!allowedCategories.Contains(request.Category))
                request.Category = "other";

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            var ticket = new SupportTicket
            {
                PlayerId = player.Id,
                Subject = request.Subject.Trim(),
                Category = request.Category,
                Status = "open",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                Messages = new List<TicketMessage>
                {
                    new TicketMessage
                    {
                        AuthorId = player.Id,
                        AuthorName = player.Username,
                        IsFromSupport = false,
                        Text = request.Message.Trim(),
                        CreatedAt = DateTime.UtcNow
                    }
                }
            };

            _context.SupportTickets.Add(ticket);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                ticketId = ticket.Id,
                message = "Тикет создан. Поддержка ответит в ближайшее время."
            });
        }

        /// <summary>
        /// Получить список своих тикетов.
        /// </summary>
        [Authorize]
        [HttpGet("tickets/my")]
        public async Task<IActionResult> GetMyTickets()
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            var tickets = await _context.SupportTickets
                .Where(t => t.PlayerId == playerId)
                .OrderByDescending(t => t.UpdatedAt)
                .ToListAsync();

            var result = tickets.Select(t => new
            {
                t.Id,
                t.Subject,
                t.Status,
                t.Category,
                t.CreatedAt,
                t.UpdatedAt,
                MessagesCount = t.Messages.Count,
                LastMessage = t.Messages.LastOrDefault()?.Text
            });

            return Ok(result);
        }

        /// <summary>
        /// Получить детали тикета.
        /// </summary>
        [Authorize]
        [HttpGet("tickets/{ticketId}")]
        public async Task<IActionResult> GetTicket(string ticketId)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var ticket = await _context.SupportTickets.FromSqlInterpolated(
                $"SELECT * FROM \"SupportTickets\" WHERE \"Id\" = {ticketId} FOR UPDATE").SingleOrDefaultAsync();
            if (ticket == null) return NotFound(new { error = "Тикет не найден" });

            // Игрок может видеть только свои тикеты (админ — все, но это позже)
            if (ticket.PlayerId != playerId)
                return NotFound(new { error = "Тикет не найден" });

            return Ok(new
            {
                ticket.Id,
                ticket.Subject,
                ticket.Status,
                ticket.Category,
                ticket.CreatedAt,
                ticket.UpdatedAt,
                Messages = ticket.Messages.Select(m => new
                {
                    m.Id,
                    m.AuthorId,
                    m.AuthorName,
                    m.IsFromSupport,
                    m.Text,
                    m.CreatedAt
                })
            });
        }

        /// <summary>
        /// Ответить в тикет.
        /// </summary>
        [Authorize]
        [HttpPost("tickets/{ticketId}/reply")]
        public async Task<IActionResult> ReplyTicket(string ticketId, [FromBody] ReplyTicketRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Message))
                return BadRequest(new { error = "Сообщение обязательно" });

            if (request.Message.Length > 5000)
                return BadRequest(new { error = "Сообщение не должно превышать 5000 символов" });

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var ticket = await _context.SupportTickets.FromSqlInterpolated(
                $"SELECT * FROM \"SupportTickets\" WHERE \"Id\" = {ticketId} FOR UPDATE").SingleOrDefaultAsync();
            if (ticket == null) return NotFound(new { error = "Тикет не найден" });

            if (ticket.PlayerId != playerId)
                return NotFound(new { error = "Тикет не найден" });

            if (ticket.Status == "closed")
                return BadRequest(new { error = "Тикет закрыт. Создайте новый." });

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            ticket.Messages.Add(new TicketMessage
            {
                AuthorId = player.Id,
                AuthorName = player.Username,
                IsFromSupport = false,
                Text = request.Message.Trim(),
                CreatedAt = DateTime.UtcNow
            });
            ticket.UpdatedAt = DateTime.UtcNow;

            if (ticket.Status == "in_progress")
                ticket.Status = "open";

            _context.Entry(ticket).Property(t => t.Messages).IsModified = true;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new { success = true, message = "Ответ добавлен" });
        }

        /// <summary>
        /// Закрыть тикет (только автор).
        /// </summary>
        [Authorize]
        [HttpPost("tickets/{ticketId}/close")]
        public async Task<IActionResult> CloseTicket(string ticketId)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var ticket = await _context.SupportTickets.FromSqlInterpolated(
                $"SELECT * FROM \"SupportTickets\" WHERE \"Id\" = {ticketId} FOR UPDATE").SingleOrDefaultAsync();
            if (ticket == null) return NotFound(new { error = "Тикет не найден" });

            if (ticket.PlayerId != playerId)
                return NotFound(new { error = "Тикет не найден" });

            if (ticket.Status == "closed")
                return BadRequest(new { error = "Тикет уже закрыт" });

            ticket.Status = "closed";
            ticket.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new { success = true, message = "Тикет закрыт" });
        }
    }
}