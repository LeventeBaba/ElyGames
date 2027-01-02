using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Requests.Logs;

namespace ElyGames.Backend.Services.Core;

public sealed class RequestValidationService : IRequestValidationService
{
    private readonly IDataValidationService _dataValidationService;


    public RequestValidationService(IDataValidationService dataValidationService)
    {
        _dataValidationService = dataValidationService;
    }




    public bool Validate(RegistrationRequest? request)
    {
        return request is not null
            && _dataValidationService.IsValidEmailAddress(request.EmailAddress)
            && _dataValidationService.IsValidUsername(request.Username)
            && (request.PublicUsername is null || _dataValidationService.IsValidUsername(request.PublicUsername))
            && _dataValidationService.IsValidPasswordSha512(request.PasswordSHA512)
            && _dataValidationService.IsValidLanguage(request.Language);
    }


    public bool Validate(LoginRequest? request)
    {
        return request is not null
            && _dataValidationService.IsValidEmailAddress(request.EmailAddress)
            && _dataValidationService.IsValidPasswordSha512(request.PasswordSHA512);
    }


    public bool Validate(EmailVerificationRequest? request)
    {
        Span<byte> decodedCode = stackalloc byte[DataLengthConstants.VerificationCodeLengthBytes];
        return request is not null
            && _dataValidationService.TryDecodeVerificationCode(request.VerificationCode, decodedCode);
    }


    public bool Validate(SendResetPasswordEmailRequest? request)
    {
        return request is not null && _dataValidationService.IsValidEmailAddress(request.Email);
    }


    public bool Validate(ResetPasswordRequest? request)
    {
        Span<byte> decodedCode = stackalloc byte[DataLengthConstants.VerificationCodeLengthBytes];
        return request is not null
            && _dataValidationService.IsValidPasswordSha512(request.NewPasswordSHA512)
            && _dataValidationService.TryDecodeVerificationCode(request.VerificationCode, decodedCode);
    }


    public bool Validate(SessionsLogoutRequest? request)
    {
        return request?.SessionIds is { Count: <= DataLengthConstants.SessionIdsMaxCount } ids
            && ids.All(id => id != Guid.Empty);
    }


    public bool Validate(EmailTemplateSearchRequest? request)
    {
        return request is not null
            && request.PageNumber is >= DataLengthConstants.EmailTemplateSearchPageNumberMin
                and <= DataLengthConstants.EmailTemplateSearchPageNumberMax
            && request.PageLength is >= DataLengthConstants.EmailTemplateSearchPageLengthMin
                and <= DataLengthConstants.EmailTemplateSearchPageLengthMax
            && _dataValidationService.IsValidEnumOptionName<EmailTemplateOrderByOptions>(request.OrderedBy)
            && request.SearchExpression is { Length: <= DataLengthConstants.EmailTemplateSearchExpressionMaxLength }
            && !request.SearchExpression.Contains('\0')
            && request.SearchFields is not null
            && (string.IsNullOrWhiteSpace(request.SearchExpression) || request.SearchFields.Count > 0)
            && request.SearchFields.All(_dataValidationService.IsValidEnumOptionName<EmailSearchFieldOptions>);
    }


    public bool Validate(UpdateEmailTemplateRequest? request)
    {
        return request is not null && (request.Name is not null || request.Subject is not null || request.Body is not null);
    }


    public bool Validate(CreateEmailTemplateRequest? request)
    {
        return request is { Name: not null, Subject: not null, Body: not null }
            && _dataValidationService.IsValidEnumOptionName<EmailTemplateType>(request.Type)
            && _dataValidationService.IsValidEnumOptionName<Language>(request.Language);
    }


    public bool Validate(ResetEmailTemplateRequest? request)
    {
        return request is not null
            && (request.Type is null || _dataValidationService.IsValidEnumOptionName<EmailTemplateType>(request.Type))
            && (request.Language is null || _dataValidationService.IsValidEnumOptionName<Language>(request.Language));
    }


    public bool Validate(UpdateRetentionPolicyRequest? request)
    {
        return request is not null && _dataValidationService.IsValidLogRetentionPeriod(request.RetentionPeriod);
    }
}
