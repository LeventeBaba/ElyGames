namespace ElyGames.Backend.Internals.EmailTemplates;

public sealed record EmailTemplateBodyValidationResult(bool HasInvalidHtml, bool HasInvalidPlaceholders);
