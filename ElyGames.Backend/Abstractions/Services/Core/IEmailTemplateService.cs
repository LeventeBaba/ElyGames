using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Responses.EmailTemplates;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailTemplateService
{
    Task SeedDefaultsAsync(CancellationToken cancellationToken);
    Task<EmailTemplate> GetActiveAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task<EmailTemplatesStatusResponse> GetEmailTemplatesStatusAsync(CancellationToken cancellationToken);
    Task<EmailTemplateSearchResponse> SearchEmailTemplatesAsync(
        EmailTemplateSearchRequest request, CancellationToken cancellationToken);
    EmailTemplateSearchOptionsResponse GetSearchOptions();
    Task<EmailTemplateDetailResponse?> GetEmailTemplateByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<EmailTemplateMutationResult> SetActiveByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<EmailTemplateMutationResult> UpdateByIdAsync(Guid id, UpdateEmailTemplateRequest request, CancellationToken cancellationToken);
    Task<EmailTemplateMutationResult> DeleteByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<(EmailTemplateResponse? Template, Dictionary<string, string[]> Errors)> CreateEmailTemplateAsync(
        CreateEmailTemplateRequest request, CancellationToken cancellationToken);
    CreateEmailTemplateOptionsResponse GetCreateEmailTemplateOptions();
    Task<ResetEmailTemplatesToDefaultResponse> ResetToDefaultAsync(
        ResetEmailTemplateRequest request, CancellationToken cancellationToken);
}
