using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Services.Core;
using ElyGames.Backend.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class AuthServiceTests
{
    private readonly LoginRequest _loginRequest = new()
    {
        EmailAddress = "person@example.com",
        PasswordSHA512 = new byte[64]
    };

    private readonly User _verifiedUser = new()
    {
        Id = Guid.NewGuid(),
        Email = "person@example.com",
        PasswordHash = [1],
        PasswordSalt = [2],
        Role = UserRole.VerifiedUser,
        RegisteredAt = DateTimeOffset.UnixEpoch,
        LastSuccessfulLoginAt = null,
        VerifiedAt = DateTimeOffset.UnixEpoch,
        Language = Language.HU
    };


    [TestMethod]
    public async Task LoginIssuesNoTokenWhenTheAccountBecomesIneligible()
    {
        var users = new FakeUserService { FoundUser = _verifiedUser, ConfirmedRole = null };
        var sessions = new RecordingDeviceSessionService();
        var uow = new FakeUnitOfWork();
        var codes = new FakeVerificationCodeService();
        var authService = CreateAuthService(uow, users, new FakePasswordHasherService { PasswordMatches = true },
            sessions, codes);

        var response = await authService.LoginAsync(_loginRequest, new DeviceProof([], [], DateTimeOffset.MaxValue), CancellationToken.None);

        Assert.AreEqual(_verifiedUser.Id, users.UpdatedUserId);
        Assert.IsNull(response);
        Assert.AreEqual(1, uow.Rollbacks);
        Assert.AreEqual(0, uow.Commits);
        Assert.IsEmpty(codes.IssuanceRequests);
        Assert.IsEmpty(sessions.SessionRequests);
    }


    [TestMethod]
    public async Task LoginUsesTheRoleConfirmedByTheUpdate()
    {
        var users = new FakeUserService { FoundUser = _verifiedUser, ConfirmedRole = UserRole.Admin };
        var sessions = new RecordingDeviceSessionService();
        var uow = new FakeUnitOfWork();
        var codes = new FakeVerificationCodeService();
        var authService = CreateAuthService(uow, users, new FakePasswordHasherService { PasswordMatches = true },
            sessions, codes);

        var response = await authService.LoginAsync(_loginRequest, new DeviceProof([], [], DateTimeOffset.MaxValue), CancellationToken.None);

        Assert.IsNotNull(response);
        Assert.HasCount(1, sessions.SessionRequests);
        Assert.AreEqual(new SessionAccount(_verifiedUser.Id, _verifiedUser.CredentialVersion, UserRole.Admin), sessions.SessionRequests[0]);
        Assert.AreEqual(1, uow.Commits);
        Assert.IsEmpty(codes.IssuanceRequests);
    }


    [TestMethod]
    public async Task UnknownAccountStillCallsPasswordVerification()
    {
        var users = new FakeUserService();
        var passwordHasher = new FakePasswordHasherService();
        var sessions = new RecordingDeviceSessionService();
        var uow = new FakeUnitOfWork();
        var codes = new FakeVerificationCodeService();
        var authService = CreateAuthService(uow, users, passwordHasher, sessions, codes);

        var response = await authService.LoginAsync(_loginRequest, new DeviceProof([], [], DateTimeOffset.MaxValue), CancellationToken.None);

        Assert.IsNull(response);
        Assert.IsNull(users.UpdatedUserId);
        Assert.AreEqual(0, uow.TransactionsStarted);
        Assert.IsEmpty(codes.IssuanceRequests);
        Assert.IsEmpty(sessions.SessionRequests);
        Assert.HasCount(1, passwordHasher.VerificationCalls);
        Assert.IsNull(passwordHasher.VerificationCalls[0].Hash);
        Assert.IsNull(passwordHasher.VerificationCalls[0].Salt);
    }


    [TestMethod]
    public async Task LoginUsesTheConfirmedUnverifiedRoleToIssueACode()
    {
        var users = new FakeUserService { FoundUser = _verifiedUser, ConfirmedRole = UserRole.UnverifiedUser };
        var uow = new FakeUnitOfWork();
        var sessions = new RecordingDeviceSessionService();
        var codes = new FakeVerificationCodeService();
        var authService = CreateAuthService(uow, users, new FakePasswordHasherService { PasswordMatches = true },
            sessions, codes);

        var response = await authService.LoginAsync(_loginRequest, new DeviceProof([], [], DateTimeOffset.MaxValue), CancellationToken.None);

        Assert.IsNotNull(response);
        CollectionAssert.AreEqual(new[] { _verifiedUser.Id }, codes.IssuanceRequests);
        Assert.AreEqual(new SessionAccount(_verifiedUser.Id, _verifiedUser.CredentialVersion, UserRole.UnverifiedUser), sessions.SessionRequests.Single());
        Assert.AreEqual(1, uow.Commits);
    }


    [TestMethod]
    public async Task VerifyEmailRollsBackConsumptionIfTheUserCannotBeUpdated()
    {
        var userId = Guid.NewGuid();
        var users = new FakeUserService
        {
            LockedRecipient = new EmailRecipient { EmailAddress = _verifiedUser.Email, Language = _verifiedUser.Language },
            CanMarkEmailVerified = false
        };
        var uow = new FakeUnitOfWork();
        var sessions = new RecordingDeviceSessionService();
        var codes = new FakeVerificationCodeService { CanConsumeCode = true };
        var authService = CreateAuthService(uow, users, new FakePasswordHasherService(),
            sessions, codes);

        var response = await authService.VerifyEmailAsync(userId, Guid.NewGuid(),
            "sample-verification-code", new DeviceProof([], [], DateTimeOffset.MaxValue), CancellationToken.None);

        Assert.IsNull(response);
        CollectionAssert.AreEqual(new[] { userId }, codes.ConsumptionRequests);
        Assert.AreEqual(1, uow.Rollbacks);
        Assert.AreEqual(0, uow.Commits);
        Assert.IsEmpty(sessions.SessionRequests);
    }


    private static AuthService CreateAuthService(FakeUnitOfWork uow, FakeUserService users,
        FakePasswordHasherService passwords, RecordingDeviceSessionService sessions, FakeVerificationCodeService codes)
    {
        var urlService = new FrontendUrlService(Options.Create(new FrontendOptions()));
        return new AuthService(uow, users, passwords, sessions, codes, new FakeEmailTemplateService(),
            new EmailBuilderService(urlService), new RecordingEmailService(), NullLogger<AuthService>.Instance);
    }
}
