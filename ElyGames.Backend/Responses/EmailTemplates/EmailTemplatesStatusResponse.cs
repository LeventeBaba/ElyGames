namespace ElyGames.Backend.Responses.EmailTemplates;

public sealed class EmailTemplatesStatusResponse
{
    public bool HasMissingActiveTemplates => MissingActiveTemplates.Count > 0;
    public required IReadOnlyList<EmailTemplateIssueGroupResponse> MissingActiveTemplates { get; init; }

    public bool HasMultipleActiveTemplates => MultipleActiveTemplates.Count > 0;
    public required IReadOnlyList<EmailTemplateIssueGroupResponse> MultipleActiveTemplates { get; init; }

    public bool HasInvalidHtml => InvalidHtmlTemplates.Count > 0;
    public required IReadOnlyList<EmailTemplateIssueGroupResponse> InvalidHtmlTemplates { get; init; }

    public bool HasInvalidPlaceholders => InvalidPlaceholderTemplates.Count > 0;
    public required IReadOnlyList<EmailTemplateIssueGroupResponse> InvalidPlaceholderTemplates { get; init; }
}
