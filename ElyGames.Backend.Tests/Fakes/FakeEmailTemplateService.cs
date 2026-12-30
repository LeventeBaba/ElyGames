using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Responses.EmailTemplates;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class FakeEmailTemplateService : IEmailTemplateService
{
    public Task SeedDefaultsAsync(CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("Simulated email template seeding failure.");
    }


    public Task<EmailTemplate> GetActiveAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplatesStatusResponse> GetEmailTemplatesStatusAsync(CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplateSearchResponse> SearchEmailTemplatesAsync(
        EmailTemplateSearchRequest request, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public EmailTemplateSearchOptionsResponse GetSearchOptions()
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplateDetailResponse?> GetEmailTemplateByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplateMutationResult> SetActiveByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplateMutationResult> UpdateByIdAsync(Guid id, UpdateEmailTemplateRequest request,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<EmailTemplateMutationResult> DeleteByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public Task<(EmailTemplateResponse? Template, Dictionary<string, string[]> Errors)> CreateEmailTemplateAsync(
        CreateEmailTemplateRequest request, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }


    public CreateEmailTemplateOptionsResponse GetCreateEmailTemplateOptions()
    {
        throw new NotSupportedException();
    }


    public Task<ResetEmailTemplatesToDefaultResponse> ResetToDefaultAsync(
        ResetEmailTemplateRequest request, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
