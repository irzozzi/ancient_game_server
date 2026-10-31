using System;
using System.Collections.Generic;

namespace AncientServer.Models
{
    public class SupportTicket
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string PlayerId { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Status { get; set; } = "open"; // open, in_progress, closed
        public string Category { get; set; } = "other"; // bug, payment, report, other
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public List<TicketMessage> Messages { get; set; } = new();
    }

    public class TicketMessage
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string AuthorId { get; set; } = string.Empty; // playerId или "support"
        public string AuthorName { get; set; } = string.Empty;
        public bool IsFromSupport { get; set; } = false;
        public string Text { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}