using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Requests.Auth;

namespace ElyGames.Backend.Services.Core;

public sealed class AuthService : IAuthService
{
    private readonly IUnitOfWork _uow;
    private readonly IUserService _userService;
    private readonly IPasswordHasherService _passwordHasherService;
    private readonly IDeviceSessionService _deviceSessionService;
    private readonly IVerificationCodeService _verificationCodeService;
    private readonly IEmailTemplateService _emailTemplateService;
    private readonly IEmailBuilderService _emailBuilderService;
    private readonly IEmailService _emailService;
    private readonly IUserSecurityActionService _securityActions;


    public AuthService(
        IUnitOfWork uow,
        IUserService userService,
        IPasswordHasherService passwordHasherService,
        IDeviceSessionService deviceSessionService,
        IVerificationCodeService verificationCodeService,
        IEmailTemplateService emailTemplateService,
        IEmailBuilderService emailBuilderService,
        IEmailService emailService,
        IUserSecurityActionService securityActions)
    {
        _uow = uow;
        _userService = userService;
        _passwordHasherService = passwordHasherService;
        _deviceSessionService = deviceSessionService;
        _verificationCodeService = verificationCodeService;
        _emailTemplateService = emailTemplateService;
        _emailBuilderService = emailBuilderService;
        _emailService = emailService;
        _securityActions = securityActions;
    }




    public Task<IssuedAuthSession?> RegisterAsync(RegistrationRequest request, DeviceProof proof, CancellationToken cancellationToken)
    {
        var language = Enum.Parse<Language>(request.Language, ignoreCase: true);
        var (hash, salt) = _passwordHasherService.HashPassword(request.PasswordSHA512, cancellationToken);

        return CompleteAuthenticationAsync(async token =>
        {
            var registeredUser = await _userService.TryRegisterUnverifiedUserAsync(
                request.EmailAddress, request.Username, request.PublicUsername, language, hash, salt, token);
            if (registeredUser is null)
            {
                return null;
            }

            var email = await PrepareConfirmationEmailAsync(registeredUser.Id, registeredUser.Email,
                registeredUser.Language, token);
            var account = new SessionAccount(registeredUser.Id, registeredUser.CredentialVersion, registeredUser.Role);
            var session = await _deviceSessionService.OpenAsync(account, proof, token);
            await _securityActions.RecordAsync(account.Id, SecurityActionType.Registration, token, deviceId: session.DeviceId);
            return (account.Id, session, email);
        }, cancellationToken);
    }


    public async Task<IssuedAuthSession?> LoginAsync(LoginRequest request, DeviceProof proof, CancellationToken cancellationToken)
    {
        var user = await _userService.FindByEmailAsync(request.EmailAddress, cancellationToken);
        var passwordMatches = _passwordHasherService.VerifyPassword(request.PasswordSHA512, user?.PasswordHash,
            user?.PasswordSalt, cancellationToken);

        if (!passwordMatches || user is null)
        {
            return null;
        }

        if (user.Role == UserRole.BannedUser)
        {
            throw new BannedAccountException();
        }

        return await CompleteAuthenticationAsync(async token =>
        {
            // Recheck the account under the same row lock used by verification and password reset.
            var confirmedRole = await _userService.TryLockLoginEligibleUserAsync(user.Id, user.CredentialVersion, token);
            if (confirmedRole is not { } role)
            {
                return null;
            }

            var email = role == UserRole.UnverifiedUser
                ? await PrepareConfirmationEmailAsync(user.Id, user.Email, user.Language, token)
                : null;
            var account = new SessionAccount(user.Id, user.CredentialVersion, role);
            var session = await _deviceSessionService.OpenAsync(account, proof, token);
            await _securityActions.RecordAsync(account.Id, SecurityActionType.Login, token, deviceId: session.DeviceId);
            return (account.Id, session, email);
        }, cancellationToken);
    }


    public Task<IssuedAuthSession?> VerifyEmailAsync(Guid userId, Guid sessionId, string code, DeviceProof proof, CancellationToken cancellationToken)
    {
        return CompleteAuthenticationAsync(async token =>
        {
            var recipient = await _userService.TryLockUnverifiedUserAsync(userId, token);
            if (recipient is null)
            {
                return null;
            }

            await _deviceSessionService.RequireBoundSessionAsync(userId, sessionId, proof, token);
            if (!await _verificationCodeService.TryConsumeEmailConfirmationCodeAsync(userId, code, token)
                || !await _userService.TryMarkEmailVerifiedAsync(userId, token))
            {
                return null;
            }

            var template = await _emailTemplateService.GetActiveAsync(
                EmailTemplateType.RegistrationSuccess, recipient.Language, token);
            await _deviceSessionService.DeleteAccountSessionsAsync(userId, token);
            var account = new SessionAccount(userId, recipient.CredentialVersion, UserRole.VerifiedUser);
            var session = await _deviceSessionService.OpenAsync(account, proof, token);
            await _securityActions.RecordAsync(userId, SecurityActionType.EmailVerification, token, deviceId: session.DeviceId);
            return (userId, session, _emailBuilderService.Build(template, recipient.EmailAddress));
        }, cancellationToken);
    }


    public async Task SendPasswordResetEmailAsync(string emailAddress, CancellationToken cancellationToken)
    {
        var user = await _userService.FindByEmailAsync(emailAddress, cancellationToken);
        if (user is null || user.Role is not (UserRole.VerifiedUser or UserRole.Admin or UserRole.SuperAdmin))
        {
            return;
        }

        var prepared = await RunTransactionAsync<(Guid UserId, Email Email)>(async token =>
        {
            var recipient = await _userService.TryLockPasswordResetUserAsync(user.Id, token);
            if (recipient is null)
            {
                return null;
            }

            var code = await _verificationCodeService.IssuePasswordResetCodeIfMissingAsync(user.Id, token);
            if (code is null)
            {
                return null;
            }

            var template = await _emailTemplateService.GetActiveAsync(
                EmailTemplateType.PasswordReset, recipient.Language, token);
            return (user.Id, _emailBuilderService.Build(template, recipient.EmailAddress, code));
        }, cancellationToken);

        if (prepared is { } message)
        {
            await SendEmailAsync(message.UserId, message.Email, cancellationToken);
        }
    }


    public async Task<bool> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var code = await _verificationCodeService.FindActivePasswordResetCodeAsync(request.VerificationCode, cancellationToken);
        if (code is null)
        {
            return false;
        }

        var (hash, salt) = _passwordHasherService.HashPassword(request.NewPasswordSHA512, cancellationToken);
        var prepared = await RunTransactionAsync<(Guid UserId, Email Email)>(async token =>
        {
            var recipient = await _userService.TryLockPasswordResetUserAsync(code.UserId, token);
            if (recipient is null || !await _verificationCodeService.TryConsumePasswordResetCodeAsync(
                code.Id, code.UserId, token))
            {
                return null;
            }

            var resetAt = await _userService.UpdatePasswordAsync(code.UserId, hash, salt, token);
            if (resetAt is null)
            {
                return null;
            }

            await _deviceSessionService.DeleteAccountSessionsAsync(code.UserId, token);
            var template = await _emailTemplateService.GetActiveAsync(
                EmailTemplateType.PasswordResetSuccessful, recipient.Language, token);
            await _securityActions.RecordAsync(code.UserId, SecurityActionType.PasswordReset, token, occurredAtUtc: resetAt);
            return (code.UserId, _emailBuilderService.Build(template, recipient.EmailAddress, resetAt: resetAt));
        }, cancellationToken);

        if (prepared is not { } message)
        {
            return false;
        }

        await SendEmailAsync(message.UserId, message.Email, cancellationToken);
        return true;
    }


    private async Task<Email?> PrepareConfirmationEmailAsync(
        Guid userId, string emailAddress, Language language, CancellationToken cancellationToken)
    {
        var code = await _verificationCodeService.IssueEmailConfirmationCodeIfMissingAsync(userId, cancellationToken);
        if (code is null)
        {
            return null;
        }

        var template = await _emailTemplateService.GetActiveAsync(
            EmailTemplateType.RegistrationConfirmation, language, cancellationToken);
        return _emailBuilderService.Build(template, emailAddress, code);
    }


    private async Task<IssuedAuthSession?> CompleteAuthenticationAsync(
        Func<CancellationToken, Task<(Guid Id, IssuedAuthSession Session, Email? Email)?>> operation,
        CancellationToken cancellationToken)
    {
        var authenticatedUser = await RunTransactionAsync(operation, cancellationToken);
        if (authenticatedUser is not { } user)
        {
            return null;
        }

        if (user.Email is not null)
        {
            await SendEmailAsync(user.Id, user.Email, cancellationToken);
        }

        return user.Session;
    }


    private Task<T?> RunTransactionAsync<T>(Func<CancellationToken, Task<T?>> operation, CancellationToken cancellationToken)
        where T : struct
    {
        return _uow.ExecuteInTransactionAsync(operation, cancellationToken, shouldCommit: result => result.HasValue);
    }


    private async Task SendEmailAsync(Guid userId, Email email, CancellationToken cancellationToken)
    {
        try
        {
            await _emailService.SendAsync(email, cancellationToken, userId);
        }
        catch (EmailDeliveryException)
        {
            // Delivery records failures. Authentication has already committed.
        }
    }
}
