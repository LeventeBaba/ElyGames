namespace ElyGames.Backend.Internals.EmailTemplates;

public sealed record EmailTemplateValidationResult(
    bool HasInvalidHtml,
    bool HasInvalidPlaceholders,
    bool HasInvalidMetadata);
