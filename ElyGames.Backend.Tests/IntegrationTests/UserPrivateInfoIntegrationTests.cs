using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class UserPrivateInfoIntegrationTests
{
    private const string Route = "/ElyGames/User/GetPrivateUserInfo";
    private string _connectionString = string.Empty;


    [TestInitialize]
    public async Task InitializeAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
    }


    [TestCleanup]
    public async Task CleanUpAsync()
    {
        if (_connectionString.Length > 0)
        {
            await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
        }
    }


    [TestMethod]
    public async Task ReturnsOnlyTheAuthenticatedUsersPrivateFields()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString);
        using var client = factory.CreateApiClient();
        await using var connection = new SqlConnection(_connectionString);
        var callerId = await SecurityActionTestData.SeedAccountAsync(
            connection, "caller@example.com", "Caller42", "River42", UserRole.UnverifiedUser, Language.HU);
        var otherId = await SecurityActionTestData.SeedAccountAsync(
            connection, "other@example.com", "Other42", null, UserRole.VerifiedUser, Language.EN_US);
        var token = await SessionTestTokens.IssueAsync(factory.Services, callerId, UserRole.UnverifiedUser);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}?userId={otherId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsTrue(response.Headers.CacheControl?.NoStore == true);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var profile = body.RootElement;
        CollectionAssert.AreEquivalent(new[] { "emailAddress", "username", "publicUsername", "role", "language" },
            profile.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.AreEqual("caller@example.com", profile.GetProperty("emailAddress").GetString());
        Assert.AreEqual("Caller42", profile.GetProperty("username").GetString());
        Assert.AreEqual("River42", profile.GetProperty("publicUsername").GetString());
        Assert.AreEqual("UnverifiedUser", profile.GetProperty("role").GetString());
        Assert.AreEqual("HU", profile.GetProperty("language").GetString());
    }


    [TestMethod]
    public async Task RejectsMissingAndRevokedSessions()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString);
        using var client = factory.CreateApiClient();
        using var anonymous = await client.GetAsync(Route);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        await using var connection = new SqlConnection(_connectionString);
        var userId = await SecurityActionTestData.SeedAccountAsync(
            connection, "owner@example.com", "Owner42", null, UserRole.VerifiedUser, Language.EN_US);
        var token = await SessionTestTokens.IssueAsync(factory.Services, userId, UserRole.VerifiedUser);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var active = await client.GetAsync(Route);
        Assert.AreEqual(HttpStatusCode.OK, active.StatusCode);
        using var profile = JsonDocument.Parse(await active.Content.ReadAsStringAsync());
        Assert.AreEqual(JsonValueKind.Null, profile.RootElement.GetProperty("publicUsername").ValueKind);

        using var logout = await client.PostAsync("/ElyGames/Auth/Logout", content: null);
        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);
        using var revoked = await client.GetAsync(Route);
        Assert.AreEqual(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }
}
