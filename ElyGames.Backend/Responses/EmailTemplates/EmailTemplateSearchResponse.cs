namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class EmailTemplateSearchResponse
{
    public required IReadOnlyList<EmailTemplateResponse> EmailTemplates { get; init; }
    public required long TotalResults { get; init; }
}
