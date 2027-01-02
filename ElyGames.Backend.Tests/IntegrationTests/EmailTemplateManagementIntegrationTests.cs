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
public sealed class EmailTemplateManagementIntegrationTests
{
    private const string Route = "/ElyGames/EmailTemplate";
    private const string ValidBody = """<p><a href="{{ActionUrl}}">Confirm</a> Code {{Code}} expires at {{ExpiresAt}}.</p>""";
    private static readonly DateTimeOffset SeededAt = new(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<UserRole, string> Tokens = new();
    private static string _connectionString = string.Empty;
    private static ElyGamesApiFactory? _factory;
    private static HttpClient _client = null!;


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
    public async Task ManagementEndpointsRequireSuperAdmin(UserRole? role, HttpStatusCode expected)
    {
        var id = Guid.NewGuid();
        using var detail = await SendAsync(HttpMethod.Get, "GetEmailTemplateById", id, role: role);
        using var activate = await SendAsync(HttpMethod.Put, "SetActiveById", id, role: role);
        using var patch = await SendAsync(HttpMethod.Patch, "UpdateById", id, new { name = "New name" }, role);
        using var delete = await SendAsync(HttpMethod.Delete, "DeleteById", id, role: role);

        Assert.AreEqual(expected, detail.StatusCode);
        Assert.AreEqual(expected, activate.StatusCode);
        Assert.AreEqual(expected, patch.StatusCode);
        Assert.AreEqual(expected, delete.StatusCode);
    }


    [TestMethod]
    public async Task UnknownIdsReturnNotFound()
    {
        var id = Guid.NewGuid();
        using var detail = await SendAsync(HttpMethod.Get, "GetEmailTemplateById", id);
        using var activate = await SendAsync(HttpMethod.Put, "SetActiveById", id);
        using var patch = await SendAsync(HttpMethod.Patch, "UpdateById", id, new { name = "New name" });
        using var delete = await SendAsync(HttpMethod.Delete, "DeleteById", id);

        Assert.AreEqual(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, activate.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, patch.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, delete.StatusCode);
    }


    [TestMethod]
    public async Task DetailReturnsRawHtmlAndPatchRepairsOneFieldAtATime()
    {
        const string brokenBody = "<p>{{Unknown}}</p>";
        var id = Guid.NewGuid();
        await ReplacePairAsync((id, false, brokenBody));

        var original = await ReadDetailAsync(id);
        Assert.AreEqual(id, original.Id);
        Assert.AreEqual("HU", original.Language);
        Assert.AreEqual("RegistrationConfirmation", original.Type);
        Assert.AreEqual(brokenBody, original.Body);
        Assert.IsFalse(original.IsActive);

        using var subjectPatch = await SendAsync(HttpMethod.Patch, "UpdateById", id,
            new { subject = "Edited subject", body = (string?)null });
        Assert.AreEqual(HttpStatusCode.OK, subjectPatch.StatusCode);
        var afterSubject = await subjectPatch.Content.ReadFromJsonAsync<EmailTemplateDetailResponse>();
        Assert.IsNotNull(afterSubject);
        Assert.AreEqual(original.Name, afterSubject.Name);
        Assert.AreEqual(brokenBody, afterSubject.Body);
        Assert.AreEqual("Edited subject", afterSubject.Subject);
        Assert.IsTrue(afterSubject.LastModifiedAt > original.LastModifiedAt);

        using var bodyPatch = await SendAsync(HttpMethod.Patch, "UpdateById", id, new { body = ValidBody });
        Assert.AreEqual(HttpStatusCode.OK, bodyPatch.StatusCode);
        var saved = await ReadDetailAsync(id);
        Assert.AreEqual(ValidBody, saved.Body);
        Assert.AreEqual(afterSubject.Subject, saved.Subject);
        Assert.AreEqual(original.CreatedAt, saved.CreatedAt);
        Assert.AreEqual(original.IsActive, saved.IsActive);

        using var noChange = await SendAsync(HttpMethod.Patch, "UpdateById", id, new { body = ValidBody });
        Assert.AreEqual(HttpStatusCode.OK, noChange.StatusCode);
        Assert.AreEqual(saved.LastModifiedAt, (await ReadDetailAsync(id)).LastModifiedAt);
    }


    [TestMethod]
    public async Task InvalidPatchRejectsAllSuppliedChanges()
    {
        var id = Guid.NewGuid();
        await ReplacePairAsync((id, true, ValidBody));
        using var empty = await SendAsync(HttpMethod.Patch, "UpdateById", id, new { subject = (string?)null });
        Assert.AreEqual(HttpStatusCode.BadRequest, empty.StatusCode);

        using var invalid = await SendAsync(HttpMethod.Patch, "UpdateById", id,
            new { name = "An otherwise valid change", subject = "Invalid {{Code}}", body = """<p id="a" id="b">{{Code}}</p>""" });
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(1, problem.GetProperty("errors").GetProperty("subject").GetArrayLength());
        Assert.AreEqual(2, problem.GetProperty("errors").GetProperty("body").GetArrayLength());

        var saved = await ReadDetailAsync(id);
        Assert.AreEqual("Test template", saved.Name);
        Assert.AreEqual("Original subject", saved.Subject);
        Assert.AreEqual(ValidBody, saved.Body);
        Assert.AreEqual(SeededAt, saved.LastModifiedAt);
    }


    [TestMethod]
    public async Task SwitchRejectsAnInvalidCandidateAndMovesTheActiveFlagToAValidOne()
    {
        var old = Guid.NewGuid();
        var invalid = Guid.NewGuid();
        var next = Guid.NewGuid();
        await ReplacePairAsync((old, true, ValidBody), (invalid, false, "<p>Missing placeholders</p>"), (next, false, ValidBody));

        using var invalidActivation = await SendAsync(HttpMethod.Put, "SetActiveById", invalid);
        Assert.AreEqual(HttpStatusCode.Conflict, invalidActivation.StatusCode);
        CollectionAssert.AreEqual(new[] { old }, await ReadActiveIdsAsync());

        using var activation = await SendAsync(HttpMethod.Put, "SetActiveById", next);
        Assert.AreEqual(HttpStatusCode.NoContent, activation.StatusCode);
        CollectionAssert.AreEqual(new[] { next }, await ReadActiveIdsAsync());
        var previous = await ReadDetailAsync(old);
        var active = await ReadDetailAsync(next);
        Assert.IsFalse(previous.IsActive);
        Assert.IsTrue(active.IsActive);
        Assert.AreEqual(previous.LastModifiedAt, active.LastModifiedAt);
        Assert.IsTrue(active.LastModifiedAt > SeededAt);

        using var alreadyActive = await SendAsync(HttpMethod.Put, "SetActiveById", next);
        Assert.AreEqual(HttpStatusCode.Conflict, alreadyActive.StatusCode);
        Assert.AreEqual(active.LastModifiedAt, (await ReadDetailAsync(next)).LastModifiedAt);
    }


    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ChoosingAnAlreadyActiveTemplateRepairsDuplicateActiveVersions(bool includeInactive)
    {
        var selected = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        var inactive = Guid.NewGuid();
        var templates = new List<(Guid, bool, string)> { (selected, true, ValidBody), (second, true, ValidBody), (third, true, ValidBody) };
        if (includeInactive)
        {
            templates.Add((inactive, false, ValidBody));
        }

        await ReplacePairAsync(templates.ToArray());
        var otherPair = await ReadActiveIdsAsync(Language.EN_US);

        using var repair = await SendAsync(HttpMethod.Put, "SetActiveById", selected);
        Assert.AreEqual(HttpStatusCode.NoContent, repair.StatusCode);
        CollectionAssert.AreEqual(new[] { selected }, await ReadActiveIdsAsync());
        CollectionAssert.AreEqual(otherPair, await ReadActiveIdsAsync(Language.EN_US));
        Assert.IsFalse((await ReadDetailAsync(second)).IsActive);
        Assert.IsFalse((await ReadDetailAsync(third)).IsActive);
        if (includeInactive)
        {
            Assert.AreEqual(SeededAt, (await ReadDetailAsync(inactive)).LastModifiedAt);
        }
    }


    [TestMethod]
    public async Task OnlyAnInactiveTemplateCanBeDeleted()
    {
        var active = Guid.NewGuid();
        var inactive = Guid.NewGuid();
        await ReplacePairAsync((active, true, ValidBody), (inactive, false, ValidBody));

        using var activeDelete = await SendAsync(HttpMethod.Delete, "DeleteById", active);
        using var inactiveDelete = await SendAsync(HttpMethod.Delete, "DeleteById", inactive);
        using var deletedDetail = await SendAsync(HttpMethod.Get, "GetEmailTemplateById", inactive);

        Assert.AreEqual(HttpStatusCode.Conflict, activeDelete.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, inactiveDelete.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deletedDetail.StatusCode);
        CollectionAssert.AreEqual(new[] { active }, await ReadActiveIdsAsync());
    }


    [TestMethod]
    public async Task ConcurrentActivationsLeaveOneActiveTemplate()
    {
        var original = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await ReplacePairAsync((original, true, ValidBody), (first, false, ValidBody), (second, false, ValidBody));

        var results = await Task.WhenAll(SendAsync(HttpMethod.Put, "SetActiveById", first),
            SendAsync(HttpMethod.Put, "SetActiveById", second));
        using var firstResponse = results[0];
        using var secondResponse = results[1];

        Assert.AreEqual(HttpStatusCode.NoContent, firstResponse.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, secondResponse.StatusCode);
        CollectionAssert.Contains(new[] { first, second }, (await ReadActiveIdsAsync()).Single());
    }


    [TestMethod]
    public async Task DeletionRacingActivationCannotDeleteTheActiveTemplate()
    {
        var original = Guid.NewGuid();
        var candidate = Guid.NewGuid();
        await ReplacePairAsync((original, true, ValidBody), (candidate, false, ValidBody));

        var results = await Task.WhenAll(SendAsync(HttpMethod.Put, "SetActiveById", candidate),
            SendAsync(HttpMethod.Delete, "DeleteById", candidate));
        using var activation = results[0];
        using var deletion = results[1];

        if (activation.StatusCode == HttpStatusCode.NoContent)
        {
            Assert.AreEqual(HttpStatusCode.Conflict, deletion.StatusCode);
            CollectionAssert.AreEqual(new[] { candidate }, await ReadActiveIdsAsync());
        }
        else
        {
            Assert.AreEqual(HttpStatusCode.NotFound, activation.StatusCode);
            Assert.AreEqual(HttpStatusCode.NoContent, deletion.StatusCode);
            CollectionAssert.AreEqual(new[] { original }, await ReadActiveIdsAsync());
        }
    }


    private static async Task ReplacePairAsync(params (Guid Id, bool Active, string Body)[] templates)
    {
        await using var connection = new SqlConnection(_connectionString);
        const byte type = (byte)EmailTemplateType.RegistrationConfirmation;
        const byte language = (byte)Language.HU;
        await connection.ExecuteAsync("DELETE FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language;",
            new { Type = type, Language = language });
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            VALUES (@Id, 'Test template', 'Original subject', @Body, @SeededAt, @SeededAt, @Active, @Type, @Language);
            """, templates.Select(template => new { template.Id, template.Body, template.Active, SeededAt, Type = type, Language = language }));
    }


    private static async Task<Guid[]> ReadActiveIdsAsync(Language language = Language.HU)
    {
        await using var connection = new SqlConnection(_connectionString);
        var ids = await connection.QueryAsync<Guid>("""
            SELECT [Id] FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language AND [IsActive] = 1;
            """, new { Type = (byte)EmailTemplateType.RegistrationConfirmation, Language = (byte)language });
        return ids.ToArray();
    }


    private static async Task<EmailTemplateDetailResponse> ReadDetailAsync(Guid id)
    {
        using var response = await SendAsync(HttpMethod.Get, "GetEmailTemplateById", id);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var template = await response.Content.ReadFromJsonAsync<EmailTemplateDetailResponse>();
        Assert.IsNotNull(template);
        return template;
    }


    private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string action, Guid id, object? body = null,
        UserRole? role = UserRole.SuperAdmin)
    {
        using var request = new HttpRequestMessage(method, $"{Route}/{action}/{id}");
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
