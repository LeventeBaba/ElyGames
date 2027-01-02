using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Responses.EmailTemplates;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class EmailTemplateStatusIntegrationTests
{
    private const string StatusRoute = "/ElyGames/EmailTemplate/GetEmailTemplatesStatus";
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;
    private static HttpClient _client = null!;
    private static readonly Dictionary<UserRole, string> Tokens = new();


    [ClassInitialize]
    public static async Task StartApiAsync(TestContext context)
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _factory = new ElyGamesApiFactory(_connectionString);
        _client = _factory.CreateApiClient();
        await using var connection = new SqlConnection(_connectionString);
        await using var scope = _factory.Services.CreateAsyncScope();
        foreach (var role in new[] { UserRole.Admin, UserRole.SuperAdmin })
        {
            var userId = Guid.NewGuid();
            await connection.ExecuteAsync("""
                INSERT INTO [dbo].[User] ([Id], [Email], [Username], [PasswordHash], [PasswordSalt], [Role], [Language])
                VALUES (@Id, @Email, @Username, 0x00, 0x00, @Role, @Language);
                """, new { Id = userId, Email = $"{userId:N}@example.com", Username = userId.ToString("N"), Role = (byte)role, Language = (byte)Language.EN_US });
            await SecurityActionTestData.SeedRegistrationAsync(connection, userId, DateTimeOffset.UtcNow, isVerified: true);
            Tokens.Add(role, await SessionTestTokens.IssueAsync(_factory.Services, userId, role));
        }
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
    [DataRow(null, HttpStatusCode.Unauthorized)]
    [DataRow(UserRole.Admin, HttpStatusCode.Forbidden)]
    public async Task DeniesRequestsWithoutTheSuperAdminRole(UserRole? role, HttpStatusCode expected)
    {
        using var response = await ReadStatusAsync(role);

        Assert.AreEqual(expected, response.StatusCode);
    }


    [TestMethod]
    public async Task SuperAdminSeesAllFourIssueCategoriesGroupedByLanguage()
    {
        using var healthy = await ReadStatusAsync(UserRole.SuperAdmin);
        Assert.AreEqual(HttpStatusCode.OK, healthy.StatusCode);
        var healthyJson = await healthy.Content.ReadFromJsonAsync<JsonElement>();
        AssertFlags(healthyJson, expected: false);
        var initial = healthyJson.Deserialize<EmailTemplatesStatusResponse>(JsonSerializerOptions.Web);
        Assert.IsNotNull(initial);
        Assert.IsEmpty(initial.MissingActiveTemplates);
        Assert.IsEmpty(initial.MultipleActiveTemplates);
        Assert.IsEmpty(initial.InvalidHtmlTemplates);
        Assert.IsEmpty(initial.InvalidPlaceholderTemplates);

        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            DELETE FROM [dbo].[EmailTemplate] WHERE [Language] = @English AND [Type] = @ResetSuccessful;
            UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0 WHERE [Language] = @Hungarian AND [Type] = @Reset;
            UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0, [Body] = '<p id="one" id="two">Welcome</p>'
            WHERE [Language] = @Hungarian AND [Type] = @Success;
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            SELECT NEWID(), [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], 1, [Type], [Language]
            FROM [dbo].[EmailTemplate] WHERE [Language] = @English AND [Type] = @Success;
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            SELECT NEWID(), [Name], [Subject], '<p>Confirm with {{WrongCode}}</p>', [CreatedAt], [LastModifiedAt], 0,
                [Type], [Language]
            FROM [dbo].[EmailTemplate] WHERE [Language] = @Hungarian AND [Type] = @Confirmation
            UNION ALL
            SELECT NEWID(), [Name], [Subject], '<p>Confirm with {{WrongCode}}</p>', [CreatedAt], [LastModifiedAt], 0,
                [Type], [Language]
            FROM [dbo].[EmailTemplate] WHERE [Language] = @Hungarian AND [Type] = @Confirmation;
            """, new
        {
            English = (byte)Language.EN_US,
            Hungarian = (byte)Language.HU,
            ResetSuccessful = (byte)EmailTemplateType.PasswordResetSuccessful,
            Reset = (byte)EmailTemplateType.PasswordReset,
            Success = (byte)EmailTemplateType.RegistrationSuccess,
            Confirmation = (byte)EmailTemplateType.RegistrationConfirmation
        });

        using var response = await ReadStatusAsync(UserRole.SuperAdmin);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var problemJson = await response.Content.ReadFromJsonAsync<JsonElement>();
        AssertFlags(problemJson, expected: true);
        var report = problemJson.Deserialize<EmailTemplatesStatusResponse>(JsonSerializerOptions.Web);
        Assert.IsNotNull(report);
        Assert.HasCount(2, report.MissingActiveTemplates);
        CollectionAssert.AreEqual(new[] { "PasswordResetSuccessful" },
            report.MissingActiveTemplates.Single(group => group.Language == "EN_US").TemplateTypes.ToArray());
        CollectionAssert.AreEquivalent(new[] { "PasswordReset", "RegistrationSuccess" },
            report.MissingActiveTemplates.Single(group => group.Language == "HU").TemplateTypes.ToArray());
        AssertSingleGroup(report.MultipleActiveTemplates, "EN_US", "RegistrationSuccess");
        AssertSingleGroup(report.InvalidHtmlTemplates, "HU", "RegistrationSuccess");
        AssertSingleGroup(report.InvalidPlaceholderTemplates, "HU", "RegistrationConfirmation");

        await using var scope = _factory!.Services.CreateAsyncScope();
        var templates = scope.ServiceProvider.GetRequiredService<IEmailTemplateService>();
        var active = await templates.GetActiveAsync(EmailTemplateType.RegistrationConfirmation, Language.HU,
            CancellationToken.None);
        Assert.IsTrue(active.IsActive);
        StringAssert.Contains(active.Body, "{{Code}}");
    }


    private static async Task<HttpResponseMessage> ReadStatusAsync(UserRole? role)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, StatusRoute);
        if (role is { } authenticatedRole)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens[authenticatedRole]);
        }

        return await _client.SendAsync(request);
    }


    private static void AssertSingleGroup(IReadOnlyList<EmailTemplateIssueGroupResponse> groups, string language, string type)
    {
        var group = groups.Single();
        Assert.AreEqual(language, group.Language);
        CollectionAssert.AreEqual(new[] { type }, group.TemplateTypes.ToArray());
    }


    private static void AssertFlags(JsonElement report, bool expected)
    {
        Assert.AreEqual(expected, report.GetProperty("hasMissingActiveTemplates").GetBoolean());
        Assert.AreEqual(expected, report.GetProperty("hasMultipleActiveTemplates").GetBoolean());
        Assert.AreEqual(expected, report.GetProperty("hasInvalidHtml").GetBoolean());
        Assert.AreEqual(expected, report.GetProperty("hasInvalidPlaceholders").GetBoolean());
    }
}
