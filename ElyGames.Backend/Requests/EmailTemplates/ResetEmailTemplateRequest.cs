namespace ElyGames.Backend.Requests.EmailTemplates;

public sealed class ResetEmailTemplateRequest
{
    public string? Type { get; init; }
    public string? Language { get; init; }
}
