namespace ElyGames.Backend.Internals.EmailTemplates;

public sealed record EmailTemplateSearchCriteria(
    long Offset,
    int PageLength,
    EmailTemplateOrderByOptions OrderedBy,
    bool? IsActive,
    string? SearchExpression,
    IReadOnlyList<EmailSearchFieldOptions> SearchFields);
