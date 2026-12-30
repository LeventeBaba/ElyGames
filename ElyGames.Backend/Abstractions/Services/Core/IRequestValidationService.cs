using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Requests.Logs;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IRequestValidationService
{
    bool Validate(RegistrationRequest? request);

    bool Validate(LoginRequest? request);

    bool Validate(EmailVerificationRequest? request);

    bool Validate(SendResetPasswordEmailRequest? request);

    bool Validate(ResetPasswordRequest? request);

    bool Validate(SessionsLogoutRequest? request);

    bool Validate(EmailTemplateSearchRequest? request);

    bool Validate(UpdateEmailTemplateRequest? request);

    bool Validate(CreateEmailTemplateRequest? request);

    bool Validate(ResetEmailTemplateRequest? request);

    bool Validate(UpdateRetentionPolicyRequest? request);
}
