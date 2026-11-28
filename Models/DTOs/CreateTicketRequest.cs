namespace AncientServer.Models.DTOs
{
    public class CreateTicketRequest
    {
        public string Subject { get; set; } = string.Empty;
        public string Category { get; set; } = "other";
        public string Message { get; set; } = string.Empty;
    }

    public class ReplyTicketRequest
    {
        public string Message { get; set; } = string.Empty;
    }
}