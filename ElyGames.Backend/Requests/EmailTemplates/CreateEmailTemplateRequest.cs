namespace ElyGames.Backend.Requests.EmailTemplates;

public sealed class CreateEmailTemplateRequest
{
    public required string Name { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }
    public required string Type { get; init; }
    public required string Language { get; init; }
}
