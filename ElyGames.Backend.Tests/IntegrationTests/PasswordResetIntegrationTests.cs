using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class PasswordResetIntegrationTests
{
    private const string AuthRoute = "/ElyGames/Auth";
    private static readonly byte[] OldPassword = SHA512.HashData("old-test-password"u8);
    private static readonly byte[] NewPassword = SHA512.HashData("new-test-password"u8);
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;
    private static HttpClient _client = null!;


    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _factory = new ElyGamesApiFactory(_connectionString);
        _client = _factory.CreateApiClient();
    }


    [ClassCleanup]
    public static async Task StopAsync()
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
    public async Task KnownAndUnknownEmailHaveTheSameResponseWhileDeliveryIsBlocked()
    {
        var email = await SeedVerifiedUserAsync(Language.HU);
        var deliveryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowDelivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory!.EmailSender.BeforeSendAsync = (message, cancellationToken) =>
        {
            if (message.RecipientAddress != email)
            {
                return Task.CompletedTask;
            }

            deliveryStarted.TrySetResult();
            return allowDelivery.Task.WaitAsync(cancellationToken);
        };

        try
        {
            var knownRequest = RequestResetEmailAsync(email);
            await deliveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var known = await knownRequest.WaitAsync(TimeSpan.FromSeconds(5));
            using var unknown = await RequestResetEmailAsync(CreateEmailAddress()).WaitAsync(TimeSpan.FromSeconds(5));
            using var invalid = await RequestResetEmailAsync("not an email");

            Assert.AreEqual(HttpStatusCode.OK, known.StatusCode);
            Assert.AreEqual(known.StatusCode, unknown.StatusCode);
            Assert.AreEqual(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        finally
        {
            allowDelivery.TrySetResult();
            _factory.EmailSender.BeforeSendAsync = null;
        }
    }


    [TestMethod]
    public async Task ResetConsumesAnUnpaddedCodeOnceAndInvalidatesEarlierCredentials()
    {
        var email = await SeedVerifiedUserAsync(Language.EN_US);
        using var priorLogin = await LoginAsync(email, OldPassword);
        Assert.AreEqual(HttpStatusCode.OK, priorLogin.StatusCode);
        var priorAuth = await priorLogin.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(priorAuth);

        var issuedAfter = DateTimeOffset.UtcNow;
        using var accepted = await RequestResetEmailAsync(email);
        Assert.AreEqual(HttpStatusCode.OK, accepted.StatusCode);
        var resetMessage = await WaitForEmailAsync(email);
        var match = Regex.Match(resetMessage.HtmlBody, @"<code[^>]*>(1-[A-Za-z0-9_-]{43})</code>");
        Assert.IsTrue(match.Success);
        var code = match.Groups[1].Value;
        StringAssert.Contains(resetMessage.HtmlBody, $"https://elygames.invalid/reset-password#code={code}");

        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
            await authService.SendPasswordResetEmailAsync(email, CancellationToken.None);
        }
        Assert.HasCount(1, _factory.EmailSender.GetAttempts(email));

        await using var connection = new SqlConnection(_connectionString);
        var codeRow = await connection.QuerySingleAsync<VerificationCode>("""
            SELECT c.* FROM [dbo].[VerificationCode] AS c
            INNER JOIN [dbo].[User] AS u ON u.[Id] = c.[UserId]
            WHERE u.[Email] = @Email AND c.[Type] = @Type;
            """, new { Email = email, Type = (byte)VerificationCodeType.PasswordReset });
        Assert.AreEqual(DigestFor(code), codeRow.Code);
        Assert.IsGreaterThanOrEqualTo(issuedAfter.AddMinutes(15), codeRow.ExpiresAt);
        Assert.IsLessThanOrEqualTo(DateTimeOffset.UtcNow.AddMinutes(15), codeRow.ExpiresAt);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = ResetAfterAsync(start.Task, code);
        var secondRequest = ResetAfterAsync(start.Task, code);
        start.SetResult();
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        using var first = responses[0];
        using var second = responses[1];
        CollectionAssert.AreEquivalent(
            new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest },
            new[] { first.StatusCode, second.StatusCode });

        Assert.AreEqual(0, await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM [dbo].[VerificationCode] WHERE [Id] = @Id;", new { codeRow.Id }));
        var emails = _factory!.EmailSender.GetAttempts(email);
        Assert.HasCount(2, emails);
        Assert.AreEqual("Your ElyGames password was reset", emails[1].Subject);
        var resetAction = (await SecurityActionTestData.ReadAsync(connection, codeRow.UserId))
            .Single(action => action.Type == SecurityActionType.PasswordReset);
        Assert.IsNull(resetAction.DeviceId);
        Assert.IsGreaterThanOrEqualTo(issuedAfter, resetAction.OccurredAtUtc);
        StringAssert.Contains(emails[1].HtmlBody, "UTC");
        Assert.IsTrue(Regex.IsMatch(emails[1].HtmlBody, @"\d{1,2}:\d{2}:\d{2}"));
        Assert.IsFalse(emails[1].HtmlBody.Contains(code, StringComparison.Ordinal));

        using var oldLogin = await LoginAsync(email, OldPassword);
        using var newLogin = await LoginAsync(email, NewPassword);
        Assert.AreEqual(HttpStatusCode.BadRequest, oldLogin.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, newLogin.StatusCode);
        var newAuth = await newLogin.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(newAuth);
        Assert.AreEqual(HttpStatusCode.Unauthorized, await ValidateTokenAsync(priorAuth.AccessToken));
        Assert.AreEqual(HttpStatusCode.OK, await ValidateTokenAsync(newAuth.AccessToken));
    }


    [TestMethod]
    public async Task ResetRejectsExpiredAndWrongPurposeCodes()
    {
        var email = await SeedVerifiedUserAsync(Language.EN_US);
        await using var connection = new SqlConnection(_connectionString);
        var userId = await connection.QuerySingleAsync<Guid>(
            "SELECT [Id] FROM [dbo].[User] WHERE [Email] = @Email;", new { Email = email });
        var expiredCode = "1-" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var wrongPurposeCode = "1-" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        await SeedCodeAsync(connection, userId, expiredCode, VerificationCodeType.PasswordReset, DateTimeOffset.UtcNow.AddMinutes(-1));
        await SeedCodeAsync(connection, userId, wrongPurposeCode, VerificationCodeType.EmailConfirmation, DateTimeOffset.UtcNow.AddHours(1));

        using var expired = await ResetAsync(expiredCode);
        using var wrongPurpose = await ResetAsync(wrongPurposeCode);
        using var oldLogin = await LoginAsync(email, OldPassword);

        Assert.AreEqual(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, wrongPurpose.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, oldLogin.StatusCode);
        Assert.IsEmpty(_factory!.EmailSender.GetAttempts(email));
    }


    private static Task<HttpResponseMessage> RequestResetEmailAsync(string email)
    {
        return _client.PostAsJsonAsync($"{AuthRoute}/SendPasswordResetEmail", new { email });
    }


    private static Task<HttpResponseMessage> ResetAsync(string code)
    {
        return _client.PostAsJsonAsync($"{AuthRoute}/ResetPassword", new { verificationCode = code, newPasswordSHA512 = NewPassword });
    }


    private static async Task<HttpResponseMessage> ResetAfterAsync(Task start, string code)
    {
        await start;
        return await ResetAsync(code);
    }


    private static Task<HttpResponseMessage> LoginAsync(string email, byte[] password)
    {
        return _client.PostAsJsonAsync($"{AuthRoute}/Login", new { emailAddress = email, passwordSHA512 = password });
    }


    private static async Task<HttpStatusCode> ValidateTokenAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{AuthRoute}/ValidateToken");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request);
        return response.StatusCode;
    }


    private static async Task<Email> WaitForEmailAsync(string email)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var attempts = _factory!.EmailSender.GetAttempts(email);
            if (attempts.Length > 0)
            {
                return attempts.Single();
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }


    private static async Task<string> SeedVerifiedUserAsync(Language language)
    {
        await using var connection = new SqlConnection(_connectionString);
        var email = CreateEmailAddress();
        var hasher = _factory!.Services.GetRequiredService<IPasswordHasherService>();
        var (hash, salt) = hasher.HashPassword(OldPassword, CancellationToken.None);
        var id = Guid.NewGuid();
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[User] ([Id], [Email], [Username], [PasswordHash], [PasswordSalt], [Role], [Language])
            VALUES (@Id, @Email, @Username, @Hash, @Salt, @Role, @Language);
            """, new { Id = id, Email = email, Username = id.ToString("N"), Hash = hash, Salt = salt,
                Role = (byte)UserRole.VerifiedUser, Language = (byte)language });
        await SecurityActionTestData.SeedRegistrationAsync(connection, id, DateTimeOffset.UtcNow, isVerified: true);
        return email;
    }


    private static Task SeedCodeAsync(SqlConnection connection, Guid userId, string code,
        VerificationCodeType type, DateTimeOffset expiresAt)
    {
        return connection.ExecuteAsync("""
            INSERT INTO [dbo].[VerificationCode] ([Id], [UserId], [Type], [Code], [ExpiresAt])
            VALUES (NEWID(), @UserId, @Type, @Code, @ExpiresAt);
            """, new { UserId = userId, Type = (byte)type, Code = DigestFor(code), ExpiresAt = expiresAt });
    }


    private static string DigestFor(string code)
    {
        return "1-" + Convert.ToHexStringLower(SHA256.HashData(Base64Url.DecodeFromChars(code.AsSpan(2))));
    }


    private static string CreateEmailAddress()
    {
        return $"reset-{Guid.NewGuid():N}@example.com";
    }
}
