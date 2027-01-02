using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Responses.EmailTemplates;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class EmailTemplateDefaultsIntegrationTests
{
    private const string Route = "/ElyGames/EmailTemplate";
    private const string ConfirmationBody = """
        <p><a href="{{ActionUrl}}">Confirm</a> Code {{Code}} expires at {{ExpiresAt}}.</p>
        """;
    private static readonly Dictionary<UserRole, string> Tokens = new();
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;
    private static HttpClient _client = null!;
    private static EmailTemplate[] _defaults = [];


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

        _defaults = (await connection.QueryAsync<EmailTemplate>("SELECT * FROM [dbo].[EmailTemplate];")).ToArray();
    }


    [TestInitialize]
    public async Task RestoreSeededTemplatesAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("DELETE FROM [dbo].[EmailTemplate];");
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            VALUES (@Id, @Name, @Subject, @Body, @CreatedAt, @LastModifiedAt, @IsActive, @Type, @Language);
            """, _defaults);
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
    public async Task DefaultManagementEndpointsRequireSuperAdmin(UserRole? role, HttpStatusCode expected)
    {
        using var create = await SendAsync(HttpMethod.Post, "CreateEmailTemplate", NewConfirmation("New template"), role);
        using var options = await SendAsync(HttpMethod.Get, "GetCreateEmailTemplateOptions", role: role);
        using var reset = await SendAsync(HttpMethod.Post, "ResetToDefault", new { language = "HU" }, role);

        Assert.AreEqual(expected, create.StatusCode);
        Assert.AreEqual(expected, options.StatusCode);
        Assert.AreEqual(expected, reset.StatusCode);
    }


    [TestMethod]
    public async Task OptionsListsCanonicalTypeAndLanguageNames()
    {
        using var response = await SendAsync(HttpMethod.Get, "GetCreateEmailTemplateOptions");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var options = await response.Content.ReadFromJsonAsync<CreateEmailTemplateOptionsResponse>();
        Assert.IsNotNull(options);
        CollectionAssert.AreEqual(new[] { "RegistrationConfirmation", "RegistrationSuccess", "PasswordReset", "PasswordResetSuccessful" },
            options.EmailTemplateTypes.ToArray());
        CollectionAssert.AreEqual(new[] { "EN_US", "HU" }, options.Languages.ToArray());
    }


    [TestMethod]
    public async Task CreateReturnsTheSavedStateAndLocationWithoutEchoingTheBody()
    {
        var original = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0 WHERE [Id] = @Id;", new { original.Id });

        using var response = await SendAsync(HttpMethod.Post, "CreateEmailTemplate", NewConfirmation("First custom template"));
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var first = json.Deserialize<EmailTemplateResponse>(JsonSerializerOptions.Web);
        Assert.IsNotNull(first);
        Assert.IsTrue(first.IsActive);
        Assert.IsFalse(json.TryGetProperty("body", out _));
        Assert.AreEqual("RegistrationConfirmation", first.Type);
        Assert.AreEqual("HU", first.Language);
        Assert.AreEqual($"{Route}/GetEmailTemplateById/{first.Id}", response.Headers.Location?.AbsolutePath);

        using var detail = await SendAsync(HttpMethod.Get, $"GetEmailTemplateById/{first.Id}");
        Assert.AreEqual(HttpStatusCode.OK, detail.StatusCode);
        var saved = await detail.Content.ReadFromJsonAsync<EmailTemplateDetailResponse>();
        Assert.IsNotNull(saved);
        Assert.AreEqual(ConfirmationBody, saved.Body);

        var second = await CreateAsync("Second custom template");
        Assert.IsFalse(second.IsActive);
        Assert.AreNotEqual(first.Id, second.Id);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.AreEqual(first.Id, versions.Single(template => template.IsActive).Id);
        Assert.HasCount(3, versions);
    }


    [TestMethod]
    public async Task CreateRejectsInvalidContentAndOptions()
    {
        var original = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        using var contentError = await SendAsync(HttpMethod.Post, "CreateEmailTemplate",
            new
            {
                name = " ",
                subject = "{{Code}}",
                body = """<p id="a" id="b">Missing link and code</p>""",
                type = "RegistrationConfirmation",
                language = "HU"
            });
        Assert.AreEqual(HttpStatusCode.BadRequest, contentError.StatusCode);
        var problem = await contentError.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.AreEqual(1, errors.GetProperty("name").GetArrayLength());
        Assert.AreEqual(1, errors.GetProperty("subject").GetArrayLength());
        Assert.AreEqual(2, errors.GetProperty("body").GetArrayLength());

        using var optionError = await SendAsync(HttpMethod.Post, "CreateEmailTemplate",
            new { name = "Name", subject = "Subject", body = ConfirmationBody, type = "1", language = "HU" });
        Assert.AreEqual(HttpStatusCode.BadRequest, optionError.StatusCode);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.AreEqual(original.Id, versions.Single().Id);
    }


    [TestMethod]
    public async Task ConcurrentCreatesForAnEmptyPairProduceOneActiveTemplate()
    {
        var original = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("DELETE FROM [dbo].[EmailTemplate] WHERE [Id] = @Id;", new { original.Id });

        var created = await Task.WhenAll(CreateAsync("Concurrent A"), CreateAsync("Concurrent B"));
        var active = created.Single(template => template.IsActive);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.HasCount(2, versions);
        Assert.AreEqual(active.Id, versions.Single(template => template.IsActive).Id);
    }


    [TestMethod]
    public async Task ResetReactivatesTheExactInactiveDefaultAndIncludesUnchangedPairs()
    {
        var exact = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        var otherLanguage = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.EN_US);
        var replacement = await CreateAsync("Active custom template");
        using var switchResponse = await SendAsync(HttpMethod.Put, $"SetActiveById/{replacement.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, switchResponse.StatusCode);

        var reset = await ResetAsync(new { type = "rEgistrationConfirmation" });
        Assert.AreEqual(1, reset.ResetCount);
        CollectionAssert.AreEqual(new[] { otherLanguage.Id, exact.Id }, reset.EmailTemplates.Select(template => template.Id).ToArray());
        Assert.IsTrue(reset.EmailTemplates.All(template => template.IsActive));
        Assert.AreEqual(otherLanguage.LastModifiedAt, reset.EmailTemplates[0].LastModifiedAt);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.HasCount(2, versions);
        Assert.AreEqual(exact.Id, versions.Single(template => template.IsActive).Id);

        var repeat = await ResetAsync(new { type = "RegistrationConfirmation", language = (string?)null });
        Assert.AreEqual(0, repeat.ResetCount);
        CollectionAssert.AreEqual(reset.EmailTemplates.Select(template => template.LastModifiedAt).ToArray(),
            repeat.EmailTemplates.Select(template => template.LastModifiedAt).ToArray());
    }


    [TestMethod]
    public async Task ResetInsertsTheBundledDefaultWhenContentDiffers()
    {
        var original = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            UPDATE [dbo].[EmailTemplate] SET [Body] = CONCAT([Body], N' ') WHERE [Id] = @Id;
            """, new { original.Id });

        var reset = await ResetAsync(new { language = "hu" });
        Assert.AreEqual(1, reset.ResetCount);
        CollectionAssert.AreEqual(Enum.GetNames<EmailTemplateType>(), reset.EmailTemplates.Select(template => template.Type).ToArray());
        Assert.IsTrue(reset.EmailTemplates.All(template => template.Language == "HU" && template.IsActive));
        var resetId = reset.EmailTemplates.Single(template => template.Type == "RegistrationConfirmation").Id;
        Assert.AreNotEqual(original.Id, resetId);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.HasCount(2, versions);
        Assert.AreEqual(resetId, versions.Single(template => template.IsActive).Id);
        Assert.AreEqual(original.Body, versions.Single(template => template.Id == resetId).Body);
        Assert.AreEqual(original.Body + " ", versions.Single(template => template.Id == original.Id).Body);
    }


    [TestMethod]
    public async Task ResetRepairsDuplicateActiveVersionsAndCountsThePairOnce()
    {
        var original = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        var later = Guid.NewGuid();
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            SELECT @Later, [Name], [Subject], [Body], DATEADD(second, 1, [CreatedAt]), [LastModifiedAt],
                1, [Type], [Language] FROM [dbo].[EmailTemplate] WHERE [Id] = @Id;
            """, new { Later = later, original.Id });

        var reset = await ResetAsync(new { type = "RegistrationConfirmation", language = "HU" });
        Assert.AreEqual(1, reset.ResetCount);
        Assert.AreEqual(original.Id, reset.EmailTemplates.Single().Id);
        Assert.AreEqual(original.LastModifiedAt, reset.EmailTemplates.Single().LastModifiedAt);
        var versions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
        Assert.AreEqual(original.Id, versions.Single(template => template.IsActive).Id);
        Assert.IsFalse(versions.Single(template => template.Id == later).IsActive);
    }


    [TestMethod]
    public async Task EmptyResetSelectsAllPairsAndRejectsAnInvalidFilter()
    {
        using var invalid = await SendAsync(HttpMethod.Post, "ResetToDefault", new { language = "" });
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

        var reset = await ResetAsync(new { });
        Assert.AreEqual(0, reset.ResetCount);
        CollectionAssert.AreEquivalent(_defaults.Select(template => template.Id).ToArray(),
            reset.EmailTemplates.Select(template => template.Id).ToArray());
    }


    [TestMethod]
    public async Task FailureOnALaterDefaultRollsBackEarlierPairChanges()
    {
        var english = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.EN_US);
        var hungarian = GetDefault(EmailTemplateType.RegistrationConfirmation, Language.HU);
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            UPDATE [dbo].[EmailTemplate] SET [Name] = N'Edited English template' WHERE [Id] = @English;
            UPDATE [dbo].[EmailTemplate] SET [IsActive] = 0 WHERE [Id] = @Hungarian;
            """, new { English = english.Id, Hungarian = hungarian.Id });
        await connection.ExecuteAsync($"""
            ALTER TABLE [dbo].[EmailTemplate] ADD CONSTRAINT [CK_Test_DisallowHungarianActivation]
                CHECK ([Id] <> '{hungarian.Id:D}' OR [IsActive] = 0);
            """);

        try
        {
            using var reset = await SendAsync(HttpMethod.Post, "ResetToDefault", new { type = "RegistrationConfirmation" });
            Assert.AreEqual(HttpStatusCode.InternalServerError, reset.StatusCode);
            var englishVersions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.EN_US);
            Assert.AreEqual(english.Id, englishVersions.Single().Id);
            Assert.AreEqual("Edited English template", englishVersions.Single().Name);
            Assert.IsTrue(englishVersions.Single().IsActive);
            var hungarianVersions = await ReadPairAsync(EmailTemplateType.RegistrationConfirmation, Language.HU);
            Assert.IsFalse(hungarianVersions.Single().IsActive);
        }
        finally
        {
            await connection.ExecuteAsync("ALTER TABLE [dbo].[EmailTemplate] DROP CONSTRAINT [CK_Test_DisallowHungarianActivation];");
        }
    }


    private static EmailTemplate GetDefault(EmailTemplateType type, Language language)
    {
        return _defaults.Single(template => template.Type == type && template.Language == language);
    }


    private static object NewConfirmation(string name)
    {
        return new { name, subject = "Confirmation subject", body = ConfirmationBody, type = "registrationConfirmation", language = "hu" };
    }


    private static async Task<EmailTemplateResponse> CreateAsync(string name)
    {
        using var response = await SendAsync(HttpMethod.Post, "CreateEmailTemplate", NewConfirmation(name));
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EmailTemplateResponse>();
        Assert.IsNotNull(result);
        return result;
    }


    private static async Task<ResetEmailTemplatesToDefaultResponse> ResetAsync(object body)
    {
        using var response = await SendAsync(HttpMethod.Post, "ResetToDefault", body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ResetEmailTemplatesToDefaultResponse>();
        Assert.IsNotNull(result);
        return result;
    }


    private static async Task<EmailTemplate[]> ReadPairAsync(EmailTemplateType type, Language language)
    {
        await using var connection = new SqlConnection(_connectionString);
        var versions = await connection.QueryAsync<EmailTemplate>("""
            SELECT * FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language;
            """, new { Type = (byte)type, Language = (byte)language });
        return versions.ToArray();
    }


    private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string action, object? body = null,
        UserRole? role = UserRole.SuperAdmin)
    {
        using var request = new HttpRequestMessage(method, $"{Route}/{action}");
        if (role is { } authenticatedRole)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens[authenticatedRole]);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
