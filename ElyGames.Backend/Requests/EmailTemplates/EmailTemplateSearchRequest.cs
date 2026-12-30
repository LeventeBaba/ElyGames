using ElyGames.Backend.Internals.EmailTemplates;

namespace ElyGames.Backend.Requests.EmailTemplates;

public sealed class EmailTemplateSearchRequest
{
    public required int PageNumber { get; init; }
    public required int PageLength { get; init; }
    public string OrderedBy { get; init; } = nameof(EmailTemplateOrderByOptions.LastModifiedAtDescending);
    public bool? IsActive { get; init; }
    public string SearchExpression { get; init; } = string.Empty;
    public IReadOnlyList<string> SearchFields { get; init; } = [];
}
