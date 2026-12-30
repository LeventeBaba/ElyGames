namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class CreateEmailTemplateOptionsResponse
{
    public required IReadOnlyList<string> EmailTemplateTypes { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
}
