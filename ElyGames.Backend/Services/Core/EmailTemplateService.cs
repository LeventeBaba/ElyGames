using System.Text.Json;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Responses.EmailTemplates;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailTemplateService : IEmailTemplateService
{
    private const string ResourcePrefix = "ElyGames.Backend.DefaultResources.EmailTemplates.";
    private readonly IUnitOfWork _uow;
    private readonly IEmailTemplateRepository _emailTemplateRepository;
    private readonly IEmailTemplateValidationService _emailTemplateValidationService;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmailTemplateService> _logger;


    public EmailTemplateService(IUnitOfWork uow, IEmailTemplateRepository emailTemplateRepository,
        IEmailTemplateValidationService emailTemplateValidationService, TimeProvider clock, ILogger<EmailTemplateService> logger)
    {
        _uow = uow;
        _emailTemplateRepository = emailTemplateRepository;
        _emailTemplateValidationService = emailTemplateValidationService;
        _clock = clock;
        _logger = logger;
    }




    public async Task SeedDefaultsAsync(CancellationToken cancellationToken)
    {
        var catalog = await ReadDefaultCatalogAsync(cancellationToken);
        var existing = (await _emailTemplateRepository.GetAllAsync(cancellationToken))
            .Select(template => (template.Type, template.Language)).ToHashSet();
        var missing = catalog.Where(entry => !existing.Contains((entry.Type, entry.Language))).ToArray();
        foreach (var entry in missing)
        {
            await _emailTemplateRepository.AcquireActivationLockAsync(entry.Type, entry.Language, cancellationToken);
        }

        var pending = new List<EmailTemplate>();
        foreach (var entry in missing)
        {
            // A running instance may have created or reset this pair since the first read.
            if (await _emailTemplateRepository.HasTemplatesAsync(entry.Type, entry.Language, cancellationToken))
            {
                continue;
            }

            var template = await ReadDefaultTemplateAsync(entry, cancellationToken);
            template.IsActive = true;
            pending.Add(template);
        }

        foreach (var template in pending)
        {
            await _emailTemplateRepository.InsertAsync(template, cancellationToken);
        }
    }


    public async Task<EmailTemplate> GetActiveAsync(
        EmailTemplateType type, Language language, CancellationToken cancellationToken)
    {
        var templates = await _emailTemplateRepository.FindActiveAsync(type, language, cancellationToken);
        if (templates.Count == 0)
        {
            throw new InvalidOperationException($"The email template for {type}/{language} is missing or inactive.");
        }

        if (templates.Count > 1)
        {
            throw new InvalidOperationException($"More than one active email template exists for {type}/{language}.");
        }

        var template = templates[0];
        RequireValidContent(template);
        return template;
    }


    public async Task<EmailTemplatesStatusResponse> GetEmailTemplatesStatusAsync(CancellationToken cancellationToken)
    {
        var templates = await _emailTemplateRepository.GetAllAsync(cancellationToken);
        var byPair = templates.ToLookup(template => (template.Language, template.Type));
        var languages = Enum.GetValues<Language>();
        var types = Enum.GetValues<EmailTemplateType>();
        var missing = new List<(Language, EmailTemplateType)>();
        var multiple = new List<(Language, EmailTemplateType)>();
        var invalidHtml = new List<(Language, EmailTemplateType)>();
        var invalidPlaceholders = new List<(Language, EmailTemplateType)>();

        foreach (var language in languages)
        {
            foreach (var type in types)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var matching = byPair[(language, type)];
                var activeCount = matching.Count(template => template.IsActive);
                if (activeCount == 0)
                {
                    missing.Add((language, type));
                }
                else if (activeCount > 1)
                {
                    multiple.Add((language, type));
                }

                var validation = matching.Select(_emailTemplateValidationService.Validate).ToArray();
                if (validation.Any(result => result.HasInvalidHtml))
                {
                    invalidHtml.Add((language, type));
                }

                if (validation.Any(result => result.HasInvalidPlaceholders))
                {
                    invalidPlaceholders.Add((language, type));
                }
            }
        }

        return new EmailTemplatesStatusResponse
        {
            MissingActiveTemplates = GroupIssues(missing),
            MultipleActiveTemplates = GroupIssues(multiple),
            InvalidHtmlTemplates = GroupIssues(invalidHtml),
            InvalidPlaceholderTemplates = GroupIssues(invalidPlaceholders)
        };
    }


    public async Task<EmailTemplateSearchResponse> SearchEmailTemplatesAsync(
        EmailTemplateSearchRequest request, CancellationToken cancellationToken)
    {
        var criteria = new EmailTemplateSearchCriteria(
            (request.PageNumber - 1L) * request.PageLength,
            request.PageLength,
            Enum.Parse<EmailTemplateOrderByOptions>(request.OrderedBy, ignoreCase: true),
            request.IsActive,
            string.IsNullOrWhiteSpace(request.SearchExpression) ? null : request.SearchExpression,
            request.SearchFields.Select(field => Enum.Parse<EmailSearchFieldOptions>(field, ignoreCase: true))
                .Distinct().ToArray());
        var (rows, totalResults) = await _emailTemplateRepository.SearchAsync(criteria, cancellationToken);

        return new EmailTemplateSearchResponse
        {
            TotalResults = totalResults,
            EmailTemplates = rows.Select(row => new EmailTemplateResponse
            {
                Id = row.Id,
                Name = row.Name,
                Subject = row.Subject,
                Type = row.Type.ToString(),
                Language = row.Language.ToString(),
                IsActive = row.IsActive,
                CreatedAt = row.CreatedAt,
                LastModifiedAt = row.LastModifiedAt
            }).ToArray()
        };
    }


    public EmailTemplateSearchOptionsResponse GetSearchOptions()
    {
        return new EmailTemplateSearchOptionsResponse
        {
            OrderedByOptions = Enum.GetNames<EmailTemplateOrderByOptions>(),
            SearchFieldOptions = Enum.GetNames<EmailSearchFieldOptions>()
        };
    }


    public async Task<EmailTemplateDetailResponse?> GetEmailTemplateByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var template = await _emailTemplateRepository.FindByIdAsync(id, cancellationToken);
        return template is null ? null : ToDetailResponse(template);
    }


    public async Task<EmailTemplateMutationResult> SetActiveByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var pair = await _emailTemplateRepository.FindPairByIdAsync(id, cancellationToken);
        if (pair is null)
        {
            return new(EmailTemplateMutationStatus.NotFound);
        }

        return await RunMutationAsync(async () =>
        {
            await _emailTemplateRepository.AcquireActivationLockAsync(pair.Value.Type, pair.Value.Language, cancellationToken);
            var template = await _emailTemplateRepository.FindByIdForUpdateAsync(id, cancellationToken);
            if (template is null)
            {
                return new(EmailTemplateMutationStatus.NotFound);
            }

            if (template.IsActive && !await _emailTemplateRepository.HasOtherActiveAsync(template, cancellationToken))
            {
                return new(EmailTemplateMutationStatus.Conflict, Detail: "This template is already the only active template.");
            }

            var problems = GetContentProblems(template);
            if (problems.Count != 0)
            {
                return new(EmailTemplateMutationStatus.Conflict,
                    Detail: $"The selected template has {string.Join(", ", problems)}. Fix it before activating it.");
            }

            await _emailTemplateRepository.SetActiveAsync(template, _clock.GetUtcNow(), cancellationToken);
            return new(EmailTemplateMutationStatus.Succeeded);
        }, cancellationToken);
    }


    public Task<EmailTemplateMutationResult> UpdateByIdAsync(Guid id, UpdateEmailTemplateRequest request,
        CancellationToken cancellationToken)
    {
        return RunMutationAsync(async () =>
        {
            var template = await _emailTemplateRepository.FindByIdForUpdateAsync(id, cancellationToken);
            if (template is null)
            {
                return new(EmailTemplateMutationStatus.NotFound);
            }

            var errors = GetContentErrors(template.Type, request.Name, request.Subject, request.Body);
            if (errors.Count != 0)
            {
                return new(EmailTemplateMutationStatus.InvalidChanges, Errors: errors);
            }

            var name = request.Name == template.Name ? null : request.Name;
            var subject = request.Subject == template.Subject ? null : request.Subject;
            var body = request.Body == template.Body ? null : request.Body;
            if (name is not null || subject is not null || body is not null)
            {
                var modifiedAt = _clock.GetUtcNow();
                await _emailTemplateRepository.UpdateContentAsync(id, name, subject, body, modifiedAt, cancellationToken);
                template.Name = name ?? template.Name;
                template.Subject = subject ?? template.Subject;
                template.Body = body ?? template.Body;
                template.LastModifiedAt = modifiedAt;
            }

            return new(EmailTemplateMutationStatus.Succeeded, Template: ToDetailResponse(template));
        }, cancellationToken);
    }


    public Task<EmailTemplateMutationResult> DeleteByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return RunMutationAsync(async () =>
        {
            var isActive = await _emailTemplateRepository.FindActiveStateForUpdateAsync(id, cancellationToken);
            if (isActive is null)
            {
                return new(EmailTemplateMutationStatus.NotFound);
            }

            if (isActive.Value)
            {
                return new(EmailTemplateMutationStatus.Conflict, Detail: "Only inactive email templates can be deleted.");
            }

            var deleted = await _emailTemplateRepository.DeleteInactiveAsync(id, cancellationToken);
            return new(deleted ? EmailTemplateMutationStatus.Succeeded : EmailTemplateMutationStatus.NotFound);
        }, cancellationToken);
    }


    public async Task<(EmailTemplateResponse? Template, Dictionary<string, string[]> Errors)> CreateEmailTemplateAsync(
        CreateEmailTemplateRequest request, CancellationToken cancellationToken)
    {
        var type = Enum.Parse<EmailTemplateType>(request.Type, ignoreCase: true);
        var language = Enum.Parse<Language>(request.Language, ignoreCase: true);
        var errors = GetContentErrors(type, request.Name, request.Subject, request.Body);
        if (errors.Count != 0)
        {
            return (null, errors);
        }

        var created = await RunWriteTransactionAsync(async () =>
        {
            await _emailTemplateRepository.AcquireActivationLockAsync(type, language, cancellationToken);
            var isActive = !await _emailTemplateRepository.HasActiveAsync(type, language, cancellationToken);
            var now = _clock.GetUtcNow();
            var template = new EmailTemplate
            {
                Id = Guid.NewGuid(),
                Name = request.Name,
                Subject = request.Subject,
                Body = request.Body,
                Type = type,
                Language = language,
                IsActive = isActive,
                CreatedAt = now,
                LastModifiedAt = now
            };
            await _emailTemplateRepository.InsertAsync(template, cancellationToken);
            return ToTemplateResponse(template);
        }, cancellationToken);

        return (created, errors);
    }


    public CreateEmailTemplateOptionsResponse GetCreateEmailTemplateOptions()
    {
        return new CreateEmailTemplateOptionsResponse
        {
            EmailTemplateTypes = Enum.GetNames<EmailTemplateType>(),
            Languages = Enum.GetNames<Language>()
        };
    }


    public async Task<ResetEmailTemplatesToDefaultResponse> ResetToDefaultAsync(
        ResetEmailTemplateRequest request, CancellationToken cancellationToken)
    {
        var type = request.Type is null ? (EmailTemplateType?)null : Enum.Parse<EmailTemplateType>(request.Type, ignoreCase: true);
        var language = request.Language is null ? (Language?)null : Enum.Parse<Language>(request.Language, ignoreCase: true);
        var catalog = await ReadDefaultCatalogAsync(cancellationToken);
        var defaults = new List<EmailTemplate>();
        foreach (var entry in catalog.Where(entry => (type is null || entry.Type == type)
            && (language is null || entry.Language == language)))
        {
            defaults.Add(await ReadDefaultTemplateAsync(entry, cancellationToken));
        }

        return await RunWriteTransactionAsync(async () =>
        {
            foreach (var template in defaults)
            {
                await _emailTemplateRepository.AcquireActivationLockAsync(template.Type, template.Language, cancellationToken);
            }

            var resetCount = 0;
            var activeTemplates = new List<EmailTemplateResponse>(defaults.Count);
            var modifiedAt = _clock.GetUtcNow();
            foreach (var defaultTemplate in defaults)
            {
                var (active, changed) = await ResetPairAsync(defaultTemplate, modifiedAt, cancellationToken);
                resetCount += changed ? 1 : 0;
                activeTemplates.Add(ToTemplateResponse(active));
            }

            return new ResetEmailTemplatesToDefaultResponse { EmailTemplates = activeTemplates, ResetCount = resetCount };
        }, cancellationToken);
    }


    private async Task<(EmailTemplate Active, bool Changed)> ResetPairAsync(
        EmailTemplate defaultTemplate, DateTimeOffset modifiedAt, CancellationToken cancellationToken)
    {
        var versions = await _emailTemplateRepository.FindVersionsForUpdateAsync(
            defaultTemplate.Type, defaultTemplate.Language, cancellationToken);
        var target = versions.FirstOrDefault(version =>
            string.Equals(version.Name, defaultTemplate.Name, StringComparison.Ordinal)
            && string.Equals(version.Subject, defaultTemplate.Subject, StringComparison.Ordinal)
            && string.Equals(version.Body, defaultTemplate.Body, StringComparison.Ordinal));

        if (target is null)
        {
            target = defaultTemplate;
            target.CreatedAt = modifiedAt;
            target.LastModifiedAt = modifiedAt;
            await _emailTemplateRepository.InsertAsync(target, cancellationToken);
        }

        if (target.IsActive && !versions.Any(version => version.IsActive && version.Id != target.Id))
        {
            return (target, false);
        }

        await _emailTemplateRepository.SetActiveAsync(target, modifiedAt, cancellationToken);
        if (!target.IsActive)
        {
            target.IsActive = true;
            target.LastModifiedAt = modifiedAt;
        }

        return (target, true);
    }


    private Task<EmailTemplateMutationResult> RunMutationAsync(
        Func<Task<EmailTemplateMutationResult>> operation, CancellationToken cancellationToken)
    {
        return RunWriteTransactionAsync(operation, cancellationToken, result => result.Status == EmailTemplateMutationStatus.Succeeded);
    }


    private async Task<TResult> RunWriteTransactionAsync<TResult>(Func<Task<TResult>> operation,
        CancellationToken cancellationToken, Func<TResult, bool>? shouldCommit = null)
    {
        await _uow.BeginTransactionAsync(cancellationToken: cancellationToken);
        try
        {
            var result = await operation();
            if (shouldCommit is null || shouldCommit(result))
            {
                await _uow.CommitAsync(cancellationToken);
            }
            else
            {
                await _uow.RollbackAsync();
            }

            return result;
        }
        catch
        {
            if (_uow.Transaction?.Connection is not null)
            {
                try
                {
                    await _uow.RollbackAsync();
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Could not roll back an email template write.");
                }
            }

            throw;
        }
    }


    private Dictionary<string, string[]> GetContentErrors(EmailTemplateType type, string? name, string? subject, string? body)
    {
        var errors = new Dictionary<string, string[]>();
        if (name is not null && !_emailTemplateValidationService.IsValidName(name))
        {
            errors.Add("name", [$"Provide a non-empty name of at most {DataLengthConstants.EmailTemplateNameMaxLength} characters."]);
        }

        if (subject is not null && !_emailTemplateValidationService.IsValidSubject(subject))
        {
            errors.Add("subject", [$"Provide a non-empty subject of at most {DataLengthConstants.EmailTemplateSubjectMaxLength} characters with no line breaks or placeholders."]);
        }

        if (body is not null)
        {
            var validation = _emailTemplateValidationService.ValidateBody(type, body);
            var messages = new List<string>();
            if (validation.HasInvalidHtml)
            {
                messages.Add("Provide valid HTML.");
            }

            if (validation.HasInvalidPlaceholders)
            {
                messages.Add("Use the required placeholders for this template type in their allowed locations.");
            }

            if (messages.Count > 0)
            {
                errors.Add("body", messages.ToArray());
            }
        }

        return errors;
    }


    private EmailTemplateResponse ToTemplateResponse(EmailTemplate template)
    {
        return new EmailTemplateResponse
        {
            Id = template.Id,
            Name = template.Name,
            Subject = template.Subject,
            Type = template.Type.ToString(),
            Language = template.Language.ToString(),
            IsActive = template.IsActive,
            CreatedAt = template.CreatedAt,
            LastModifiedAt = template.LastModifiedAt
        };
    }


    private EmailTemplateDetailResponse ToDetailResponse(EmailTemplate template)
    {
        return new EmailTemplateDetailResponse
        {
            Id = template.Id,
            Name = template.Name,
            Subject = template.Subject,
            Body = template.Body,
            Type = template.Type.ToString(),
            Language = template.Language.ToString(),
            IsActive = template.IsActive,
            CreatedAt = template.CreatedAt,
            LastModifiedAt = template.LastModifiedAt
        };
    }


    private IReadOnlyList<EmailTemplateIssueGroupResponse> GroupIssues(IEnumerable<(Language Language, EmailTemplateType Type)> pairs)
    {
        return pairs.GroupBy(pair => pair.Language)
            .Select(group => new EmailTemplateIssueGroupResponse
            {
                Language = group.Key.ToString(),
                TemplateTypes = group.Select(pair => pair.Type.ToString()).ToArray()
            }).ToArray();
    }


    private async Task<IReadOnlyList<EmailTemplateSeedEntry>> ReadDefaultCatalogAsync(CancellationToken cancellationToken)
    {
        await using var catalog = OpenResource("index.json");
        var entries = await JsonSerializer.DeserializeAsync(catalog, EmailTemplateJsonContext.Default.EmailTemplateSeedEntryArray,
            cancellationToken) ?? throw new InvalidOperationException("The default email template catalog is empty.");
        var byPair = entries.ToDictionary(entry => (entry.Type, entry.Language));
        var types = Enum.GetValues<EmailTemplateType>();
        var languages = Enum.GetValues<Language>();
        if (byPair.Count != types.Length * languages.Length)
        {
            throw new InvalidOperationException("The catalog must list one default email template for every type and language.");
        }

        // Startup and reset take pair locks in the same type/language order.
        var ordered = new List<EmailTemplateSeedEntry>(byPair.Count);
        foreach (var type in types)
        {
            foreach (var language in languages)
            {
                if (!byPair.TryGetValue((type, language), out var entry) || entry.BodyFile != $"{type}.html")
                {
                    throw new InvalidOperationException($"The catalog has an invalid default email template for {type}/{language}.");
                }

                ordered.Add(entry);
            }
        }

        return ordered;
    }


    private async Task<EmailTemplate> ReadDefaultTemplateAsync(EmailTemplateSeedEntry entry, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(OpenResource($"{entry.Language}.{entry.BodyFile}"));
        var now = _clock.GetUtcNow();
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Name = entry.Name,
            Subject = entry.Subject,
            Body = await reader.ReadToEndAsync(cancellationToken),
            CreatedAt = now,
            LastModifiedAt = now,
            IsActive = false,
            Type = entry.Type,
            Language = entry.Language
        };
        RequireValidContent(template);
        return template;
    }


    private Stream OpenResource(string name)
    {
        return typeof(EmailTemplateService).Assembly.GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"Could not find embedded email resource '{name}'.");
    }


    private void RequireValidContent(EmailTemplate template)
    {
        var problems = GetContentProblems(template);
        if (problems.Count != 0)
        {
            throw new InvalidOperationException(
                $"The email template for {template.Type}/{template.Language} has {string.Join(", ", problems)}.");
        }
    }


    private List<string> GetContentProblems(EmailTemplate template)
    {
        var validation = _emailTemplateValidationService.Validate(template);
        var problems = new List<string>();
        if (validation.HasInvalidHtml)
        {
            problems.Add("invalid HTML");
        }

        if (validation.HasInvalidPlaceholders)
        {
            problems.Add("invalid placeholders");
        }

        if (validation.HasInvalidMetadata)
        {
            problems.Add("invalid name or subject");
        }

        return problems;
    }
}
