using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class AuthIntegrationTests
{
    private const string AuthRoute = "/ElyGames/Auth";
    private const string SampleVerificationCode = "1-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static readonly byte[] Password = SHA512.HashData("integration-test-password"u8);
    private static readonly byte[] WrongPassword = SHA512.HashData("incorrect-test-password"u8);
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;
    private static HttpClient _client = null!;
    private static Guid _validJwtSubject;
    private static Guid _validSessionId;


    [ClassInitialize]
    public static async Task StartApiAsync(TestContext context)
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _factory = new ElyGamesApiFactory(_connectionString);
        _client = _factory.CreateApiClient();
        await using var connection = new SqlConnection(_connectionString);
        _validJwtSubject = await SeedUserAsync(connection, CreateEmailAddress(), UserRole.VerifiedUser, isVerified: true);
        var seeded = await SessionTestTokens.IssueAsync(_factory.Services, _validJwtSubject, UserRole.VerifiedUser);
        _validSessionId = Guid.Parse(new JsonWebToken(seeded).GetClaim("sid").Value);
    }


    [ClassCleanup]
    public static async Task StopApiAsync()
    {
        try
        {
            _client?.Dispose();
            if (_factory is not null)
            {
                await _factory.DisposeAsync();
            }
        }
        finally
        {
            if (_connectionString.Length > 0)
            {
                await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
            }
        }
    }


    [TestMethod]
    public async Task RegistrationAndVerificationIssueTokensForThePersistedRole()
    {
        var emailAddress = CreateEmailAddress();
        var beforeRegistration = DateTimeOffset.UtcNow;
        using var registration = await RegisterAsync(emailAddress, "Hu");
        var afterRegistration = DateTimeOffset.UtcNow;
        Assert.AreEqual(HttpStatusCode.OK, registration.StatusCode);

        await using var connection = new SqlConnection(_connectionString);
        var registeredUser = await ReadUserAsync(connection, emailAddress);

        Assert.AreEqual(Language.HU, registeredUser.Language);
        Assert.AreEqual(UserRole.UnverifiedUser, registeredUser.Role);
        Assert.IsNull(registeredUser.VerifiedAt);
        Assert.IsNull(registeredUser.LastSuccessfulLoginAt);
        var unverifiedToken = await AssertUsableTokenAsync(registration, registeredUser.Id, UserRole.UnverifiedUser);

        var code = await ReadActiveEmailCodeAsync(connection, registeredUser.Id);
        var confirmation = _factory!.EmailSender.GetAttempts(emailAddress).Single();
        Assert.AreEqual("Erősítsd meg a ElyGames-fiókod e-mail-címét", confirmation.Subject);
        var submittedCode = ReadEmailedCode(confirmation);
        Assert.AreEqual(StoredDigestFor(submittedCode), code.Code);
        Assert.AreNotEqual(submittedCode, code.Code);
        Assert.IsGreaterThanOrEqualTo(beforeRegistration.AddHours(24), code.ExpiresAt);
        Assert.IsLessThanOrEqualTo(afterRegistration.AddHours(24), code.ExpiresAt);
        StringAssert.Contains(confirmation.HtmlBody, $"https://elygames.invalid/verify-email#code={submittedCode}");
        Assert.IsFalse((await registration.Content.ReadAsStringAsync()).Contains(submittedCode, StringComparison.Ordinal));

        using var digestAttempt = await VerifyEmailAsync(unverifiedToken, code.Code);
        Assert.AreEqual(HttpStatusCode.BadRequest, digestAttempt.StatusCode);

        using var verification = await VerifyEmailAsync(unverifiedToken, submittedCode);
        Assert.AreEqual(HttpStatusCode.OK, verification.StatusCode);
        await AssertUsableTokenAsync(verification, registeredUser.Id, UserRole.VerifiedUser);

        var verifiedUser = await ReadUserAsync(connection, emailAddress);
        Assert.AreEqual(UserRole.VerifiedUser, verifiedUser.Role);
        Assert.IsNotNull(verifiedUser.VerifiedAt);
        Assert.IsGreaterThanOrEqualTo(registeredUser.RegisteredAt, verifiedUser.VerifiedAt.Value);
        Assert.IsFalse(await CodeExistsAsync(connection, code.Id));
        var delivered = _factory.EmailSender.GetAttempts(emailAddress);
        Assert.HasCount(2, delivered);
        Assert.AreEqual("Sikeres ElyGames-regisztráció", delivered[1].Subject);
        Assert.IsFalse(delivered[1].HtmlBody.Contains(submittedCode, StringComparison.Ordinal));

        using var login = await LoginAsync(emailAddress, Password);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        await AssertUsableTokenAsync(login, registeredUser.Id, UserRole.VerifiedUser);
        Assert.IsNotNull((await ReadUserAsync(connection, emailAddress)).LastSuccessfulLoginAt);
    }


    [TestMethod]
    public async Task ConcurrentDuplicateRegistrationCreatesOneAccount()
    {
        var emailAddress = CreateEmailAddress();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = RegisterAfterAsync(start.Task, emailAddress);
        var secondRequest = RegisterAfterAsync(start.Task, emailAddress.ToUpperInvariant());

        start.SetResult();
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        using var first = responses[0];
        using var second = responses[1];

        CollectionAssert.AreEquivalent(
            new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest },
            new[] { first.StatusCode, second.StatusCode });
        await ReadBadRequestAsync(first.StatusCode == HttpStatusCode.BadRequest ? first : second);

        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(1, await CountUsersAsync(connection, emailAddress));
    }


    [TestMethod]
    [DataRow("%%%invalid-base64%%%", "HU")]
    [DataRow(null, "unsupported")]
    public async Task InvalidRegistrationReturnsBadRequestWithoutCreatingAUser(string? passwordBase64, string language)
    {
        var emailAddress = CreateEmailAddress();
        using var response = await _client.PostAsJsonAsync($"{AuthRoute}/Register", new
        {
            emailAddress,
            passwordSHA512 = passwordBase64 ?? Convert.ToBase64String(Password),
            language
        });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(0, await CountUsersAsync(connection, emailAddress));
    }


    [TestMethod]
    public async Task UnknownAccountAndWrongPasswordHaveTheSameGenericResponse()
    {
        await using var connection = new SqlConnection(_connectionString);
        var emailAddress = CreateEmailAddress();
        await SeedUserAsync(connection, emailAddress, UserRole.VerifiedUser, isVerified: true);

        using var unknownAccount = await LoginAsync(CreateEmailAddress(), Password);
        using var wrongPassword = await LoginAsync(emailAddress, WrongPassword);

        var genericResponse = await ReadBadRequestAsync(unknownAccount);
        var wrongPasswordResponse = await ReadBadRequestAsync(wrongPassword);
        Assert.IsTrue(JsonNode.DeepEquals(genericResponse, wrongPasswordResponse));
        Assert.IsNull((await ReadUserAsync(connection, emailAddress)).LastSuccessfulLoginAt);
    }


    [TestMethod]
    public async Task BannedAccountStatusIsReturnedOnlyForACorrectPassword()
    {
        await using var connection = new SqlConnection(_connectionString);
        var emailAddress = CreateEmailAddress();
        await SeedUserAsync(connection, emailAddress, UserRole.BannedUser, isVerified: true);

        using var wrongPassword = await LoginAsync(emailAddress, WrongPassword);
        await ReadBadRequestAsync(wrongPassword);

        using var correctPassword = await LoginAsync(emailAddress, Password);
        Assert.AreEqual(HttpStatusCode.Unauthorized, correctPassword.StatusCode);
        Assert.IsFalse((await correctPassword.Content.ReadAsStringAsync())
            .Contains("accessToken", StringComparison.OrdinalIgnoreCase));
        Assert.IsNull((await ReadUserAsync(connection, emailAddress)).LastSuccessfulLoginAt);
    }


    [TestMethod]
    public async Task RegistrationRollsBackWhenTheConfirmationTemplateIsInactive()
    {
        await using var connection = new SqlConnection(_connectionString);
        var templateId = await connection.QuerySingleAsync<Guid>("""
            UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0 OUTPUT INSERTED.[Id]
            WHERE [Type] = @Type AND [Language] = @Language;
            """, new { Type = (byte)EmailTemplateType.RegistrationConfirmation, Language = (byte)Language.HU });

        try
        {
            var emailAddress = CreateEmailAddress();
            using var registration = await RegisterAsync(emailAddress, "HU");

            Assert.AreEqual(HttpStatusCode.InternalServerError, registration.StatusCode);
            var body = await registration.Content.ReadAsStringAsync();
            Assert.IsFalse(body.Contains("accessToken", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(body.Contains("missing or inactive", StringComparison.Ordinal));
            Assert.AreEqual(0, await CountUsersAsync(connection, emailAddress));
            Assert.IsEmpty(_factory!.EmailSender.GetAttempts(emailAddress));
        }
        finally
        {
            await connection.ExecuteAsync("UPDATE [dbo].[EmailTemplate] SET [IsActive] = 1 WHERE [Id] = @Id;",
                new { Id = templateId });
        }

        using var nextResponse = await ValidateTokenAsync(CreateTestToken("valid"));
        Assert.AreEqual(HttpStatusCode.OK, nextResponse.StatusCode);
    }


    [TestMethod]
    public async Task UnverifiedLoginReusesAnActiveCodeAndConcurrentLoginsReplaceAnExpiredCodeOnce()
    {
        await using var connection = new SqlConnection(_connectionString);
        var emailAddress = CreateEmailAddress();
        using var registration = await RegisterAsync(emailAddress, "HU");
        Assert.AreEqual(HttpStatusCode.OK, registration.StatusCode);
        var user = await ReadUserAsync(connection, emailAddress);
        var issuedCode = await ReadActiveEmailCodeAsync(connection, user.Id);

        using var login = await LoginAsync(emailAddress, Password);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        await AssertUsableTokenAsync(login, user.Id, UserRole.UnverifiedUser);
        var reusedCode = await ReadActiveEmailCodeAsync(connection, user.Id);
        Assert.AreEqual(issuedCode.Id, reusedCode.Id);
        Assert.AreEqual(issuedCode.Code, reusedCode.Code);
        Assert.AreEqual(issuedCode.ExpiresAt, reusedCode.ExpiresAt);
        Assert.HasCount(1, _factory!.EmailSender.GetAttempts(emailAddress));
        Assert.IsNotNull((await ReadUserAsync(connection, emailAddress)).LastSuccessfulLoginAt);

        await connection.ExecuteAsync("""
            UPDATE [dbo].[VerificationCode]
            SET [ExpiresAt] = DATEADD(hour, -1, SYSUTCDATETIME())
            WHERE [Id] = @Id;
            """, new { issuedCode.Id });

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = LoginAfterAsync(start.Task, emailAddress);
        var secondRequest = LoginAfterAsync(start.Task, emailAddress);
        start.SetResult();
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        using var first = responses[0];
        using var second = responses[1];
        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);
        var firstToken = (await first.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken;
        var secondToken = (await second.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken;
        using var firstStatus = await ValidateTokenAsync(firstToken);
        using var secondStatus = await ValidateTokenAsync(secondToken);
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized },
            new[] { firstStatus.StatusCode, secondStatus.StatusCode });

        // QuerySingleAsync fails if concurrent login creates two active rows.
        var replacement = await ReadActiveEmailCodeAsync(connection, user.Id);
        Assert.AreNotEqual(issuedCode.Id, replacement.Id);
        Assert.AreNotEqual(issuedCode.Code, replacement.Code);
        var sent = _factory.EmailSender.GetAttempts(emailAddress);
        Assert.HasCount(2, sent);
        Assert.AreEqual(StoredDigestFor(ReadEmailedCode(sent[1])), replacement.Code);
    }


    [TestMethod]
    [DataRow("no-token", HttpStatusCode.Unauthorized)]
    [DataRow("invalid-subject", HttpStatusCode.Unauthorized)]
    [DataRow("verified-role", HttpStatusCode.Forbidden)]
    public async Task VerifyEmailRequiresAnUnverifiedJwtWithAUserId(string scenario, HttpStatusCode expectedStatus)
    {
        var accessToken = scenario switch
        {
            "no-token" => null,
            "invalid-subject" => CreateTestToken("valid", UserRole.UnverifiedUser, "invalid"),
            "verified-role" => CreateTestToken("valid"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var response = await VerifyEmailAsync(accessToken, SampleVerificationCode);

        Assert.AreEqual(expectedStatus, response.StatusCode);
    }


    [TestMethod]
    [DataRow("padded")]
    [DataRow("expired")]
    [DataRow("wrong-owner")]
    [DataRow("wrong-purpose")]
    [DataRow("different-case")]
    public async Task VerifyEmailRejectsCodesThatAreNotUsableByTheAuthenticatedUser(string scenario)
    {
        await using var connection = new SqlConnection(_connectionString);
        var emailAddress = CreateEmailAddress();
        var userId = await SeedUserAsync(connection, emailAddress, UserRole.UnverifiedUser, isVerified: false);
        var codeOwner = scenario == "wrong-owner"
            ? await SeedUserAsync(connection, CreateEmailAddress(), UserRole.UnverifiedUser, isVerified: false)
            : userId;
        var expiresAt = scenario == "expired" ? DateTimeOffset.UtcNow.AddHours(-1) : DateTimeOffset.UtcNow.AddHours(1);
        var codeType = scenario == "wrong-purpose" ? VerificationCodeType.PasswordReset : VerificationCodeType.EmailConfirmation;
        var codeId = await SeedCodeAsync(connection, codeOwner, codeType, expiresAt);
        var suppliedCode = scenario switch
        {
            "padded" => SampleVerificationCode + "=",
            "different-case" => "1-a" + SampleVerificationCode[3..],
            _ => SampleVerificationCode
        };
        var jwt = await SessionTestTokens.IssueAsync(_factory!.Services, userId, UserRole.UnverifiedUser, _factory.ProofSigner.Thumbprint);

        using var response = await VerifyEmailAsync(jwt, suppliedCode);

        await ReadBadRequestAsync(response);
        Assert.IsTrue(await CodeExistsAsync(connection, codeId));
        var user = await ReadUserAsync(connection, emailAddress);
        Assert.AreEqual(UserRole.UnverifiedUser, user.Role);
        Assert.IsNull(user.VerifiedAt);
    }


    [TestMethod]
    public async Task ConcurrentVerificationCanOnlyConsumeTheCodeOnce()
    {
        var emailAddress = CreateEmailAddress();
        using var registration = await RegisterAsync(emailAddress, "HU");
        Assert.AreEqual(HttpStatusCode.OK, registration.StatusCode);
        await using var connection = new SqlConnection(_connectionString);
        var user = await ReadUserAsync(connection, emailAddress);
        var token = await AssertUsableTokenAsync(registration, user.Id, UserRole.UnverifiedUser);
        var code = await ReadActiveEmailCodeAsync(connection, user.Id);
        var submittedCode = ReadEmailedCode(_factory!.EmailSender.GetAttempts(emailAddress).Single());

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = VerifyAfterAsync(start.Task, token, submittedCode);
        var secondRequest = VerifyAfterAsync(start.Task, token, submittedCode);
        start.SetResult();
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        using var first = responses[0];
        using var second = responses[1];

        CollectionAssert.AreEquivalent(
            new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest },
            new[] { first.StatusCode, second.StatusCode });
        Assert.IsFalse(await CodeExistsAsync(connection, code.Id));
        Assert.HasCount(2, _factory.EmailSender.GetAttempts(emailAddress));
    }


    [TestMethod]
    public async Task CleanupDeletesExpiredCodesAndKeepsActiveCodes()
    {
        await using var connection = new SqlConnection(_connectionString);
        var userId = await SeedUserAsync(connection, CreateEmailAddress(), UserRole.UnverifiedUser, isVerified: false);
        var oldId = await SeedCodeAsync(
            connection, userId, VerificationCodeType.PasswordReset, DateTimeOffset.UtcNow.AddHours(-1));
        var activeId = await SeedCodeAsync(
            connection, userId, VerificationCodeType.EmailConfirmation, DateTimeOffset.UtcNow.AddHours(1));

        await using var scope = _factory!.Services.CreateAsyncScope();
        var verificationCodes = scope.ServiceProvider.GetRequiredService<IVerificationCodeService>();
        var removed = await verificationCodes.DeleteExpiredAsync(CancellationToken.None);

        Assert.IsGreaterThanOrEqualTo(1, removed);
        Assert.IsFalse(await CodeExistsAsync(connection, oldId));
        Assert.IsTrue(await CodeExistsAsync(connection, activeId));
    }


    [TestMethod]
    [DataRow("missing")]
    [DataRow("expired")]
    [DataRow("wrong-signature")]
    [DataRow("wrong-issuer")]
    [DataRow("wrong-audience")]
    public async Task ValidateTokenRejectsInvalidCredentials(string scenario)
    {
        using var response = await ValidateTokenAsync(scenario == "missing" ? null : CreateTestToken(scenario));

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }


    [TestMethod]
    [DataRow(UserRole.BannedUser, true)]
    [DataRow(UserRole.VerifiedUser, false)]
    public async Task SqlLoginUpdateRechecksAccountEligibility(UserRole role, bool keepVerification)
    {
        await using var connection = new SqlConnection(_connectionString);
        var emailAddress = CreateEmailAddress();
        var userId = await SeedUserAsync(connection, emailAddress, UserRole.VerifiedUser, isVerified: true);
        await connection.ExecuteAsync("""
            UPDATE [dbo].[User]
            SET [Role] = @Role,
                [VerifiedAt] = CASE WHEN @KeepVerification = 1 THEN [VerifiedAt] ELSE NULL END
            WHERE [Id] = @Id;
            """, new { Id = userId, Role = (byte)role, KeepVerification = keepVerification });

        await using var scope = _factory!.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var confirmedRole = await repository.TryUpdateLastSuccessfulLoginAsync(
            userId, 0, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.IsNull(confirmedRole);
        Assert.IsNull((await ReadUserAsync(connection, emailAddress)).LastSuccessfulLoginAt);
    }


    [TestMethod]
    public async Task SmtpFailureKeepsTheCommittedAccountAndDoesNotTriggerAnotherAttemptOnLogin()
    {
        var emailAddress = CreateEmailAddress();
        var sender = _factory!.EmailSender;
        sender.FailingRecipient = emailAddress;
        sender.FailureKind = EmailDeliveryFailureKind.Temporary;
        try
        {
            using var registration = await RegisterAsync(emailAddress, "EN_US");
            Assert.AreEqual(HttpStatusCode.OK, registration.StatusCode);
        }
        finally
        {
            sender.FailingRecipient = null;
            sender.FailureKind = EmailDeliveryFailureKind.Permanent;
        }

        await using var connection = new SqlConnection(_connectionString);
        var user = await ReadUserAsync(connection, emailAddress);
        var code = await ReadActiveEmailCodeAsync(connection, user.Id);
        using var login = await LoginAsync(emailAddress, Password);

        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        await AssertUsableTokenAsync(login, user.Id, UserRole.UnverifiedUser);
        Assert.AreEqual(code.Id, (await ReadActiveEmailCodeAsync(connection, user.Id)).Id);
        var retry = await connection.QuerySingleAsync<EmailRetryQueueItem>(
            "SELECT * FROM [dbo].[EmailRetryQueueItem] WHERE [UserId] = @Id;", new { user.Id });
        Assert.AreEqual(code.ExpiresAt, retry.ExpiresAt);
        Assert.AreEqual(0, retry.RetryCount);
        Assert.HasCount(1, sender.GetAttempts(emailAddress));
    }


    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task MultipleOrNoActiveWelcomeTemplatesRollBackVerification(bool duplicate)
    {
        var emailAddress = CreateEmailAddress();
        using var registration = await RegisterAsync(emailAddress, "Hu");
        Assert.AreEqual(HttpStatusCode.OK, registration.StatusCode);

        await using var connection = new SqlConnection(_connectionString);
        var user = await ReadUserAsync(connection, emailAddress);
        var token = await AssertUsableTokenAsync(registration, user.Id, UserRole.UnverifiedUser);
        var submittedCode = ReadEmailedCode(_factory!.EmailSender.GetAttempts(emailAddress).Single());
        var code = await ReadActiveEmailCodeAsync(connection, user.Id);
        var templateId = await connection.QuerySingleAsync<Guid>("""
            SELECT [Id] FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language;
            """, new { Type = (byte)EmailTemplateType.RegistrationSuccess, Language = (byte)Language.HU });

        var duplicateId = Guid.NewGuid();
        try
        {
            if (duplicate)
            {
                await connection.ExecuteAsync("""
                    INSERT INTO [dbo].[EmailTemplate]
                        ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
                    SELECT @DuplicateId, [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], 1, [Type], [Language]
                    FROM [dbo].[EmailTemplate] WHERE [Id] = @TemplateId;
                    """, new { DuplicateId = duplicateId, TemplateId = templateId });
            }
            else
            {
                await connection.ExecuteAsync("UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0 WHERE [Id] = @Id;",
                    new { Id = templateId });
            }

            using var verification = await VerifyEmailAsync(token, submittedCode);
            Assert.AreEqual(HttpStatusCode.InternalServerError, verification.StatusCode);
            Assert.AreEqual(UserRole.UnverifiedUser, (await ReadUserAsync(connection, emailAddress)).Role);
            Assert.IsTrue(await CodeExistsAsync(connection, code.Id));
            Assert.HasCount(1, _factory.EmailSender.GetAttempts(emailAddress));
        }
        finally
        {
            if (duplicate)
            {
                await connection.ExecuteAsync("DELETE FROM [dbo].[EmailTemplate] WHERE [Id] = @Id;",
                    new { Id = duplicateId });
            }
            else
            {
                await connection.ExecuteAsync("UPDATE [dbo].[EmailTemplate] SET [IsActive] = 1 WHERE [Id] = @Id;",
                    new { Id = templateId });
            }
        }
    }


    private static string ReadEmailedCode(Email email)
    {
        var match = Regex.Match(email.HtmlBody, @"<code[^>]*>(1-[A-Za-z0-9_-]{43})</code>");
        Assert.IsTrue(match.Success);
        return match.Groups[1].Value;
    }


    private static string StoredDigestFor(string code)
    {
        return "1-" + Convert.ToHexStringLower(SHA256.HashData(Base64Url.DecodeFromChars(code.AsSpan(2))));
    }


    private static string CreateEmailAddress()
    {
        return $"integration-{Guid.NewGuid():N}@example.com";
    }


    private static Task<HttpResponseMessage> RegisterAsync(string emailAddress, string language)
    {
        return _client.PostAsJsonAsync($"{AuthRoute}/Register", new RegistrationRequest
        {
            EmailAddress = emailAddress,
            PasswordSHA512 = Password,
            Language = language
        });
    }


    private static async Task<HttpResponseMessage> RegisterAfterAsync(Task start, string emailAddress)
    {
        await start;
        return await RegisterAsync(emailAddress, "HU");
    }


    private static Task<HttpResponseMessage> LoginAsync(string emailAddress, byte[] password)
    {
        return _client.PostAsJsonAsync($"{AuthRoute}/Login", new LoginRequest
        {
            EmailAddress = emailAddress,
            PasswordSHA512 = password
        });
    }


    private static async Task<HttpResponseMessage> LoginAfterAsync(Task start, string emailAddress)
    {
        await start;
        return await LoginAsync(emailAddress, Password);
    }


    private static async Task<HttpResponseMessage> VerifyAfterAsync(Task start, string token, string code)
    {
        await start;
        return await VerifyEmailAsync(token, code);
    }


    private static async Task<HttpResponseMessage> VerifyEmailAsync(string? accessToken, string code)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{AuthRoute}/VerifyEmail");
        request.Content = JsonContent.Create(new EmailVerificationRequest { VerificationCode = code });
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await _client.SendAsync(request);
    }


    private static async Task<HttpResponseMessage> ValidateTokenAsync(string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{AuthRoute}/ValidateToken");
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await _client.SendAsync(request);
    }


    private static async Task<string> AssertUsableTokenAsync(
        HttpResponseMessage response, Guid userId, UserRole expectedRole)
    {
        var body = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(body);

        var token = new JsonWebToken(body.AccessToken);
        Assert.AreEqual(userId.ToString("D"), token.Subject);
        Assert.AreEqual(expectedRole.ToString(), token.GetClaim("role").Value);
        Assert.AreEqual(new DateTimeOffset(token.ValidTo), body.ExpiresAt);
        Assert.AreEqual(TimeSpan.FromMinutes(5), token.ValidTo - token.IssuedAt);

        using var validation = await ValidateTokenAsync(body.AccessToken);
        Assert.AreEqual(HttpStatusCode.OK, validation.StatusCode);
        Assert.IsEmpty(await validation.Content.ReadAsStringAsync());
        return body.AccessToken;
    }


    private static string CreateTestToken(string scenario, UserRole role = UserRole.VerifiedUser, string? subject = null)
    {
        var now = DateTime.UtcNow;
        var signingKey = scenario == "wrong-signature"
            ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32))
            : _factory!.SigningKey;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = scenario == "wrong-issuer" ? "another-issuer" : ElyGamesApiFactory.TokenIssuer,
            Audience = scenario == "wrong-audience" ? "another-audience" : ElyGamesApiFactory.TokenAudience,
            IssuedAt = now.AddMinutes(-10),
            NotBefore = now.AddMinutes(-10),
            Expires = scenario == "expired" ? now.AddMinutes(-5) : now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject ?? _validJwtSubject.ToString("D"),
                ["role"] = role.ToString(),
                ["sid"] = _validSessionId.ToString("D"),
                ["cv"] = 0
            }
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }


    private static async Task<JsonObject?> ReadBadRequestAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        if (body.Length == 0)
        {
            return null;
        }

        var problem = JsonNode.Parse(body)!.AsObject();
        Assert.AreEqual("Bad Request", problem["title"]?.GetValue<string>());
        Assert.IsNull(problem["detail"]);
        Assert.IsFalse(problem.ContainsKey("accessToken"));
        problem.Remove("traceId");
        return problem;
    }


    private static Task<int> CountUsersAsync(SqlConnection connection, string emailAddress)
    {
        return connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM [dbo].[User] WHERE [Email] = @Email;", new { Email = emailAddress });
    }


    private static Task<User> ReadUserAsync(SqlConnection connection, string emailAddress)
    {
        return connection.QuerySingleAsync<User>(
            "SELECT * FROM [dbo].[User] WHERE [Email] = @Email;", new { Email = emailAddress });
    }


    private static Task<VerificationCode> ReadActiveEmailCodeAsync(SqlConnection connection, Guid userId)
    {
        return connection.QuerySingleAsync<VerificationCode>("""
            SELECT [Id], [Code], [ExpiresAt], [Type], [UserId]
            FROM [dbo].[VerificationCode]
            WHERE [UserId] = @UserId AND [Type] = @EmailConfirmation AND [ExpiresAt] > SYSUTCDATETIME();
            """, new { UserId = userId, EmailConfirmation = (byte)VerificationCodeType.EmailConfirmation });
    }


    private static async Task<bool> CodeExistsAsync(SqlConnection connection, Guid codeId)
    {
        var count = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM [dbo].[VerificationCode] WHERE [Id] = @Id;", new { Id = codeId });
        return count == 1;
    }


    private static async Task<Guid> SeedCodeAsync(
        SqlConnection connection, Guid userId, VerificationCodeType type, DateTimeOffset expiresAt)
    {
        var id = Guid.NewGuid();
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[VerificationCode] ([Id], [Code], [ExpiresAt], [Type], [UserId])
            VALUES (@Id, @Code, @ExpiresAt, @Type, @UserId);
            """, new { Id = id, Code = StoredDigestFor(SampleVerificationCode), ExpiresAt = expiresAt, Type = (byte)type, UserId = userId });
        return id;
    }


    private static async Task<Guid> SeedUserAsync(
        SqlConnection connection, string emailAddress, UserRole role, bool isVerified)
    {
        var hasher = _factory!.Services.GetRequiredService<IPasswordHasherService>();
        var (hash, salt) = hasher.HashPassword(Password, CancellationToken.None);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[User] ([Id], [Email], [PasswordHash], [PasswordSalt], [Role], [RegisteredAt],
                [LastSuccessfulLoginAt], [VerifiedAt], [Language])
            VALUES (@Id, @Email, @Hash, @Salt, @Role, @Now, NULL, @VerifiedAt, @Language);
            """, new
        {
            Id = id,
            Email = emailAddress,
            Hash = hash,
            Salt = salt,
            Role = (byte)role,
            Now = now,
            VerifiedAt = isVerified ? now : (DateTimeOffset?)null,
            Language = (byte)Language.HU
        });

        return id;
    }
}
