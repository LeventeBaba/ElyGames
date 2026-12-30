using ElyGames.Backend.Responses.EmailTemplates;

namespace ElyGames.Backend.Internals.EmailTemplates;

public sealed record EmailTemplateMutationResult(
    EmailTemplateMutationStatus Status,
    EmailTemplateDetailResponse? Template = null,
    string? Detail = null,
    Dictionary<string, string[]>? Errors = null);
