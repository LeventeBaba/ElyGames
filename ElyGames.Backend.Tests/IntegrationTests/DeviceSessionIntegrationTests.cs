using ElyGames.Backend.Internals;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class DeviceSessionIntegrationTests
{
    private const string Auth = "/ElyGames/Auth/";
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private string _connectionString = string.Empty;


    [TestInitialize]
    public async Task SetUpAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
    }


    [TestCleanup]
    public async Task CleanUpAsync()
    {
        await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
    }


    [TestMethod]
    public async Task LogoutInvalidatesCopiedBearerAndOnlyEndsTheSelectedDevice()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var primary = new DeviceProofSigner(_clock);
        using var otherDevice = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        using var register = await SendProofAsync(client, primary, "Register", body: credentials);
        var (access, refresh) = await ReadTokensAsync(register);
        using var login = await SendProofAsync(client, otherDevice, "Login", body: credentials);
        var (otherAccess, otherCookie) = await ReadTokensAsync(login);

        using var copied = factory.CreateApiClient(prepareProof: false);
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(copied, access));

        using var logout = new HttpRequestMessage(HttpMethod.Post, Auth + "Logout");
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        logout.Headers.TryAddWithoutValidation("Cookie", otherCookie);
        using var ended = await copied.SendAsync(logout);
        Assert.AreEqual(HttpStatusCode.NoContent, ended.StatusCode);
        Assert.IsFalse(ended.Headers.Contains("Set-Cookie"));
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, access));
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(client, otherAccess));
        using var refused = await SendProofAsync(client, primary, "Refresh", refresh);
        Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.AreEqual(1, await SessionCountAsync());

        await using var restarted = new ElyGamesApiFactory(_connectionString, clock: _clock, signingKey: factory.SigningKey);
        using var restartedClient = restarted.CreateApiClient(prepareProof: false);
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(restartedClient, access));
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(restartedClient, otherAccess));
        Assert.AreEqual(1, await SessionCountAsync());
    }


    [TestMethod]
    public async Task ExpiredAccessCanRefreshOnlyWithTheBoundKeyAndTokenReuseEndsTheSession()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var device = new DeviceProofSigner(_clock);
        using var wrong = new DeviceProofSigner(_clock);
        using var signedIn = await SendProofAsync(client, device, "Register", body: NewRegistration());
        var (access, refresh) = await ReadTokensAsync(signedIn);
        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, access));

        using var wrongKey = await SendProofAsync(client, wrong, "Refresh", refresh);
        Assert.AreEqual(HttpStatusCode.Unauthorized, wrongKey.StatusCode);
        Assert.AreEqual(1, await SessionCountAsync());

        using var response = await SendProofAsync(client, device, "Refresh", refresh);
        var (rotatedAccess, rotatedRefresh) = await ReadTokensAsync(response);
        Assert.AreNotEqual(refresh, rotatedRefresh);
        Assert.AreEqual(new JsonWebToken(access).GetClaim("sid").Value, new JsonWebToken(rotatedAccess).GetClaim("sid").Value);
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(client, rotatedAccess));

        using var reuse = await SendProofAsync(client, device, "Refresh", refresh);
        Assert.AreEqual(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, rotatedAccess));
        using var currentAfterReuse = await SendProofAsync(client, device, "Refresh", rotatedRefresh);
        Assert.AreEqual(HttpStatusCode.Unauthorized, currentAfterReuse.StatusCode);
        Assert.AreEqual(0, await SessionCountAsync());
    }


    [TestMethod]
    public async Task RefreshAndLogoutSerializeAndExpiredSessionsAreRemoved()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var device = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        using var signedIn = await SendProofAsync(client, device, "Register", body: credentials);
        var (access, refresh) = await ReadTokensAsync(signedIn);

        using var logout = new HttpRequestMessage(HttpMethod.Post, Auth + "Logout");
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var refreshTask = SendProofAsync(client, device, "Refresh", refresh);
        var logoutTask = client.SendAsync(logout);
        await Task.WhenAll(refreshTask, logoutTask);
        using var refreshResponse = await refreshTask;
        using var logoutResponse = await logoutTask;
        Assert.AreEqual(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        if (refreshResponse.StatusCode == HttpStatusCode.OK)
        {
            var (candidate, _) = await ReadTokensAsync(refreshResponse);
            Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, candidate));
        }
        else
        {
            Assert.AreEqual(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
        }

        Assert.AreEqual(0, await SessionCountAsync());
        using var signedInAgain = await SendProofAsync(client, device, "Login", body: credentials);
        var (newAccess, _) = await ReadTokensAsync(signedInAgain);
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(client, newAccess));
        _clock.Advance(TimeSpan.FromDays(8));
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, newAccess));
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDeviceSessionService>().CleanUpAsync(CancellationToken.None);
        Assert.AreEqual(0, await SessionCountAsync());
    }


    [TestMethod]
    public async Task RefreshProofCanEndExpiredBearerSessionAndExactProofReplayDoesNotRevoke()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var device = new DeviceProofSigner(_clock);
        using var signedIn = await SendProofAsync(client, device, "Register", body: NewRegistration());
        var (_, refresh) = await ReadTokensAsync(signedIn);
        var url = new Uri(client.BaseAddress!, Auth + "Refresh");
        using var challenge = await client.SendAsync(CreateRequest("Refresh", refresh, null, null));
        Assert.AreEqual(HttpStatusCode.BadRequest, challenge.StatusCode);
        var proof = device.Sign(url, challenge.Headers.GetValues(DeviceSessionConstants.NonceHeader).Single());
        using var initial = await client.SendAsync(CreateRequest("Refresh", refresh, proof, null));
        var (access, rotated) = await ReadTokensAsync(initial);
        using var duplicate = await client.SendAsync(CreateRequest("Refresh", refresh, proof, null));
        Assert.AreEqual(HttpStatusCode.Unauthorized, duplicate.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(client, access));

        _clock.Advance(TimeSpan.FromMinutes(6));
        using var logout = await SendProofAsync(client, device, "Logout", rotated);
        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.AreEqual(0, await SessionCountAsync());
    }


    [TestMethod]
    public async Task CapacityKeepsActiveDevicesAndBoundsRefreshRecords()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock, deviceLimit: 1,
            refreshTokenLimit: 2);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var first = new DeviceProofSigner(_clock);
        using var second = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        using var signedIn = await SendProofAsync(client, first, "Register", body: credentials);
        var (access, _) = await ReadTokensAsync(signedIn);

        using var conflict = await SendProofAsync(client, second, "Login", body: credentials);
        Assert.AreEqual(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, await CheckAsync(client, access));

        using var logout = new HttpRequestMessage(HttpMethod.Post, Auth + "Logout");
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var ended = await client.SendAsync(logout);
        Assert.AreEqual(HttpStatusCode.NoContent, ended.StatusCode);

        using var installed = await SendProofAsync(client, second, "Login", body: credentials);
        var (_, refresh) = await ReadTokensAsync(installed);
        using var firstRotation = await SendProofAsync(client, second, "Refresh", refresh);
        var (newAccess, rotated) = await ReadTokensAsync(firstRotation);
        using var overCap = await SendProofAsync(client, second, "Refresh", rotated);
        Assert.AreEqual(HttpStatusCode.Unauthorized, overCap.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, await CheckAsync(client, newAccess));
        Assert.AreEqual(0, await SessionCountAsync());

        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(1, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.Device;"));
        Assert.AreEqual(0, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.DeviceSessionRefreshToken;"));
    }


    private static object NewRegistration()
    {
        return new
        {
            EmailAddress = $"session-{Guid.NewGuid():N}@example.com",
            Username = Guid.NewGuid().ToString("N"),
            PasswordSHA512 = RandomNumberGenerator.GetBytes(64),
            Language = "EN_US"
        };
    }


    private static async Task<HttpResponseMessage> SendProofAsync(HttpClient client, DeviceProofSigner signer, string action,
        string? cookie = null, object? body = null)
    {
        using var request = CreateRequest(action, cookie, null, body);
        using var challenge = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.BadRequest, challenge.StatusCode);
        var nonce = challenge.Headers.GetValues(DeviceSessionConstants.NonceHeader).Single();
        var proof = signer.Sign(new Uri(client.BaseAddress!, Auth + action), nonce);
        using var signed = CreateRequest(action, cookie, proof, body);
        return await client.SendAsync(signed);
    }


    private static HttpRequestMessage CreateRequest(string action, string? cookie, string? proof, object? body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Auth + action);
        request.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        if (proof is not null)
        {
            request.Headers.TryAddWithoutValidation(DeviceSessionConstants.ProofHeader, proof);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }


    private static async Task<(string Access, string Cookie)> ReadTokensAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(body);
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        StringAssert.Contains(cookie, "httponly", StringComparison.OrdinalIgnoreCase);
        StringAssert.Contains(cookie, "secure", StringComparison.OrdinalIgnoreCase);
        StringAssert.Contains(cookie, "samesite=strict", StringComparison.OrdinalIgnoreCase);
        Assert.AreEqual("/ElyGames/Auth", Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(cookie).Path.Value);
        return (body.AccessToken, cookie.Split(';')[0]);
    }


    private static async Task<HttpStatusCode> CheckAsync(HttpClient client, string access)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Auth + "ValidateToken");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }


    private async Task<int> SessionCountAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        return await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.DeviceSession;");
    }
}
