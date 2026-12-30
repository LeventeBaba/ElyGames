namespace ElyGames.Backend.Internals.EmailDelivery;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public string SenderAddress { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SmtpUsername { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
}
