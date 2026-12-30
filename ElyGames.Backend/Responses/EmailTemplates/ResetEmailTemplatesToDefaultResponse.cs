namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class ResetEmailTemplatesToDefaultResponse
{
    public required IReadOnlyList<EmailTemplateResponse> EmailTemplates { get; init; }
    public required int ResetCount { get; init; }
}
