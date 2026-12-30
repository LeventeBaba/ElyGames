namespace ElyGames.Backend.Requests.EmailTemplates;

public sealed class UpdateEmailTemplateRequest
{
    public string? Name { get; init; }
    public string? Subject { get; init; }
    public string? Body { get; init; }
}
