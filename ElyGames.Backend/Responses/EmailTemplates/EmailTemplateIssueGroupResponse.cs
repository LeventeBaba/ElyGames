using ElyGames.Backend.Internals;

namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class EmailTemplateIssueGroupResponse
{
    public required string Language { get; init; }
    public required IReadOnlyList<string> TemplateTypes { get; init; }
}
