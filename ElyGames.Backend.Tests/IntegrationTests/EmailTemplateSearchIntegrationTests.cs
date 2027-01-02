using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
public sealed class EmailTemplateSearchIntegrationTests
{
    private const string SearchRoute = "/ElyGames/EmailTemplate/SearchEmailTemplates";
    private const string OptionsRoute = "/ElyGames/EmailTemplate/GetSearchOptions";
    private static readonly Guid FirstRegistration = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondRegistration = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid RegistrationNotice = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid PunctuationTemplate = Guid.Parse("00000000-0000-0000-0000-000000000004");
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

        await connection.ExecuteAsync("""
            DELETE FROM [dbo].[EmailTemplate];
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            VALUES
                (@FirstRegistration, 'Registration', 'Welcome', REPLICATE(CAST(N'x' AS nvarchar(max)), 5000) + N'árvíz',
                    @BaseTime, @BaseTime, 1, @Confirmation, @Hungarian),
                (@SecondRegistration, 'Registration', 'Welcome draft', '<p>Draft</p>',
                    @BaseTime, DATEADD(day, 1, @BaseTime), 0, @Confirmation, @Hungarian),
                (@RegistrationNotice, 'Notice', 'Registration alert', '<p>Reminder</p>',
                    DATEADD(day, 1, @BaseTime), DATEADD(day, 2, @BaseTime), 1, @Confirmation, @English),
                (@PunctuationTemplate, 'Offer 10%_[~]', 'Literal ? * \ tags', '<p>Offer</p>',
                    DATEADD(day, 2, @BaseTime), DATEADD(day, 3, @BaseTime), 1, @Confirmation, @English);
            """, new
        {
            FirstRegistration,
            SecondRegistration,
            RegistrationNotice,
            PunctuationTemplate,
            BaseTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            Confirmation = (byte)EmailTemplateType.RegistrationConfirmation,
            Hungarian = (byte)Language.HU,
            English = (byte)Language.EN_US
        });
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
    public async Task BothEndpointsRequireSuperAdmin(UserRole? role, HttpStatusCode expected)
    {
        using var search = await SendAsync(SearchRoute, role, new { pageNumber = 1, pageLength = 10 });
        using var options = await SendAsync(OptionsRoute, role);

        Assert.AreEqual(expected, search.StatusCode);
        Assert.AreEqual(expected, options.StatusCode);
    }


    [TestMethod]
    public async Task OptionsPublishesCanonicalFieldNamesAndUsableSorts()
    {
        using var response = await SendAsync(OptionsRoute, UserRole.SuperAdmin);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var options = await response.Content.ReadFromJsonAsync<EmailTemplateSearchOptionsResponse>();
        Assert.IsNotNull(options);
        CollectionAssert.AreEqual(new[] { "Name", "Subject", "Body" }, options.SearchFieldOptions.ToArray());
        CollectionAssert.AreEqual(new[]
        {
            "LastModifiedAtDescending", "LastModifiedAtAscending", "CreatedAtDescending", "CreatedAtAscending",
            "NameAscending", "NameDescending", "SubjectAscending", "SubjectDescending"
        }, options.OrderedByOptions.ToArray());

        foreach (var order in options.OrderedByOptions)
        {
            var page = await SearchAsync(new { pageNumber = 1, pageLength = 1, orderedBy = order });
            Assert.HasCount(1, page.EmailTemplates, order);
            Assert.AreEqual(4L, page.TotalResults, order);
        }
    }


    [TestMethod]
    public async Task InvalidSearchInputReturnsBadRequest()
    {
        using var missingPage = await SendAsync(SearchRoute, UserRole.SuperAdmin, new { pageLength = 10 });
        using var missingFields = await SendAsync(SearchRoute, UserRole.SuperAdmin,
            new { pageNumber = 1, pageLength = 10, searchExpression = "Registration" });

        Assert.AreEqual(HttpStatusCode.BadRequest, missingPage.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, missingFields.StatusCode);
    }


    [TestMethod]
    [DataRow("reg??tration", null, 3)]
    [DataRow("reg*tion", true, 2)]
    [DataRow("REGISTRATION", false, 1)]
    public async Task TextMatchesAnySelectedFieldAndActivityFiltersTheResult(string expression, bool? isActive, int count)
    {
        var result = await SearchAsync(new
        {
            pageNumber = 1,
            pageLength = 10,
            searchExpression = expression,
            searchFields = new[] { "NAME", "subject", "name" },
            isActive
        });

        var expectedIds = isActive switch
        {
            true => new[] { RegistrationNotice, FirstRegistration },
            false => new[] { SecondRegistration },
            null => new[] { RegistrationNotice, SecondRegistration, FirstRegistration }
        };
        Assert.AreEqual((long)count, result.TotalResults);
        CollectionAssert.AreEqual(expectedIds, result.EmailTemplates.Select(template => template.Id).ToArray());
    }


    [TestMethod]
    [DataRow("%", "Name")]
    [DataRow("_", "Name")]
    [DataRow("[~]", "Name")]
    [DataRow(@"Literal \? \* \\ tags", "Subject")]
    public async Task TreatsSqlPatternSyntaxAndEscapedWildcardsAsLiteralText(string expression, string field)
    {
        var result = await SearchAsync(new
        {
            pageNumber = 1, pageLength = 10, searchExpression = expression, searchFields = new[] { field }
        });

        Assert.AreEqual(1L, result.TotalResults);
        Assert.AreEqual(PunctuationTemplate, result.EmailTemplates.Single().Id);
    }


    [TestMethod]
    public async Task BodySearchIsCaseInsensitiveAccentSensitiveAndKeepsBodiesOutOfTheResponse()
    {
        using var response = await SendAsync(SearchRoute, UserRole.SuperAdmin,
            new { pageNumber = 1, pageLength = 1, searchExpression = "ÁRVÍZ", searchFields = new[] { "Body" } });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var bodyMatch = document.RootElement.GetProperty("emailTemplates")[0];
        Assert.AreEqual(FirstRegistration, bodyMatch.GetProperty("id").GetGuid());
        Assert.AreEqual("HU", bodyMatch.GetProperty("language").GetString());
        Assert.AreEqual("RegistrationConfirmation", bodyMatch.GetProperty("type").GetString());
        Assert.IsFalse(bodyMatch.TryGetProperty("body", out _));

        var accentMismatch = await SearchAsync(new
        {
            pageNumber = 1, pageLength = 1, searchExpression = "arviz", searchFields = new[] { "Body" }
        });
        Assert.AreEqual(0L, accentMismatch.TotalResults);
        Assert.IsEmpty(accentMismatch.EmailTemplates);
    }


    [TestMethod]
    public async Task TiedSortValuesPageByIdAndTheCountSurvivesAnEmptyPage()
    {
        var first = await ReadNamePageAsync(1);
        var second = await ReadNamePageAsync(2);
        var pastEnd = await ReadNamePageAsync(3);

        Assert.AreEqual(FirstRegistration, first.EmailTemplates.Single().Id);
        Assert.AreEqual(SecondRegistration, second.EmailTemplates.Single().Id);
        Assert.AreEqual(2L, first.TotalResults);
        Assert.AreEqual(2L, second.TotalResults);
        Assert.AreEqual(2L, pastEnd.TotalResults);
        Assert.IsEmpty(pastEnd.EmailTemplates);
    }


    private static Task<EmailTemplateSearchResponse> ReadNamePageAsync(int pageNumber)
    {
        return SearchAsync(new
        {
            pageNumber,
            pageLength = 1,
            orderedBy = "nameAscending",
            searchExpression = "Registration",
            searchFields = new[] { "Name" }
        });
    }


    private static async Task<EmailTemplateSearchResponse> SearchAsync(object body)
    {
        using var response = await SendAsync(SearchRoute, UserRole.SuperAdmin, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EmailTemplateSearchResponse>();
        Assert.IsNotNull(result);
        return result;
    }


    private static async Task<HttpResponseMessage> SendAsync(string route, UserRole? role, object? body = null)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, route);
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
