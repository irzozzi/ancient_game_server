namespace AncientServer.Models.DTOs
{
    public class AttachEmailRequest
    {
        public string Email { get; set; } = string.Empty;
    }

    public class ConfirmEmailRequest
    {
        public string Token { get; set; } = string.Empty;
    }
}