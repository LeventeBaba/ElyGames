using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface IEmailTemplateRepository
{
    Task<IReadOnlyList<EmailTemplate>> FindActiveAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken);
    Task<(IReadOnlyList<EmailTemplateSearchRow> Rows, long TotalResults)> SearchAsync(
        EmailTemplateSearchCriteria criteria, CancellationToken cancellationToken);
    Task InsertAsync(EmailTemplate template, CancellationToken cancellationToken);
    Task<EmailTemplate?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<EmailTemplate?> FindByIdForUpdateAsync(Guid id, CancellationToken cancellationToken);
    Task<(EmailTemplateType Type, Language Language)?> FindPairByIdAsync(Guid id, CancellationToken cancellationToken);
    Task AcquireActivationLockAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task<bool> HasTemplatesAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task<bool> HasActiveAsync(EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task<bool> HasOtherActiveAsync(EmailTemplate template, CancellationToken cancellationToken);
    Task<IReadOnlyList<EmailTemplate>> FindVersionsForUpdateAsync(
        EmailTemplateType type, Language language, CancellationToken cancellationToken);
    Task SetActiveAsync(EmailTemplate template, DateTimeOffset modifiedAt, CancellationToken cancellationToken);
    Task UpdateContentAsync(Guid id, string? name, string? subject, string? body,
        DateTimeOffset modifiedAt, CancellationToken cancellationToken);
    Task<bool?> FindActiveStateForUpdateAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> DeleteInactiveAsync(Guid id, CancellationToken cancellationToken);
}
