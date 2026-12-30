namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class EmailTemplateSearchOptionsResponse
{
    public required IReadOnlyList<string> OrderedByOptions { get; init; }
    public required IReadOnlyList<string> SearchFieldOptions { get; init; }
}
