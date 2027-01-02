using ElyGames.Backend.Internals;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Responses.Auth;
using ElyGames.Backend.Responses.Devices;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Time.Testing;
using JsonWebToken = Microsoft.IdentityModel.JsonWebTokens.JsonWebToken;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class DeviceManagementIntegrationTests
{
    private const string Auth = "/ElyGames/Auth/";
    private const string Devices = "/ElyGames/Device/";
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
    public async Task ReadsScopeDevicesToTheOwnerAndShowOnlyActiveSessions()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var primaryKey = new DeviceProofSigner(_clock);
        using var secondaryKey = new DeviceProofSigner(_clock);
        using var foreignKey = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        var (primary, _) = await SignInAsync(client, primaryKey, credentials);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var (secondary, _) = await SignInAsync(client, secondaryKey, credentials, login: true);
        var (foreign, _) = await SignInAsync(client, foreignKey, NewRegistration());
        var foreignDeviceId = (await ReadDevicesAsync(client, foreign)).Single().DeviceId;

        var devices = await ReadDevicesAsync(client, primary);
        Assert.HasCount(2, devices);
        var other = devices[0];
        var current = devices[1];
        Assert.IsTrue(other.LastSignedInAtUtc > current.LastSignedInAtUtc);
        Assert.IsFalse(other.IsCurrentDevice);
        Assert.IsTrue(current.IsCurrentDevice);
        Assert.AreEqual(1, other.ActiveSessionCount);
        Assert.AreEqual(1, current.ActiveSessionCount);
        Assert.AreNotEqual(foreignDeviceId, other.DeviceId);
        Assert.AreNotEqual(foreignDeviceId, current.DeviceId);

        using var currentResponse = await SendAsync(client, HttpMethod.Get,
            Devices + $"GetSessionsByDeviceId/{current.DeviceId}", primary);
        Assert.AreEqual(HttpStatusCode.OK, currentResponse.StatusCode);
        var currentSession = (await currentResponse.Content.ReadFromJsonAsync<UserSessionResponse[]>())!.Single();
        Assert.AreEqual(SessionId(primary), currentSession.SessionId);
        Assert.IsTrue(currentSession.IsCurrentSession);
        Assert.IsTrue(currentSession.AbsoluteExpiresAtUtc >= currentSession.ExpiresAtUtc);

        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("UPDATE dbo.DeviceSession SET ExpiresAtUtc = @Expiry WHERE Id = @Id;",
            new { Expiry = _clock.GetUtcNow().AddSeconds(-1), Id = SessionId(secondary) });
        var afterExpiry = await ReadDevicesAsync(client, primary);
        Assert.AreEqual(0, afterExpiry.Single(device => device.DeviceId == other.DeviceId).ActiveSessionCount);
        using var expired = await SendAsync(client, HttpMethod.Get, Devices + $"GetSessionsByDeviceId/{other.DeviceId}", primary);
        Assert.AreEqual(HttpStatusCode.OK, expired.StatusCode);
        Assert.IsEmpty((await expired.Content.ReadFromJsonAsync<UserSessionResponse[]>())!);

        using var missing = await SendAsync(client, HttpMethod.Get, Devices + $"GetSessionsByDeviceId/{Guid.NewGuid()}", primary);
        using var forbidden = await SendAsync(client, HttpMethod.Get, Devices + $"GetSessionsByDeviceId/{foreignDeviceId}", primary);
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.AreEqual(missing.StatusCode, forbidden.StatusCode);
    }


    [TestMethod]
    public async Task DeviceDeletionRequiresTheCurrentDeviceKeyAndDeletesOnlyAnOwnedTarget()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var callerKey = new DeviceProofSigner(_clock);
        using var targetKey = new DeviceProofSigner(_clock);
        using var foreignKey = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        var (caller, _) = await SignInAsync(client, callerKey, credentials);
        var (target, targetCookie) = await SignInAsync(client, targetKey, credentials, login: true);
        var (foreign, _) = await SignInAsync(client, foreignKey, NewRegistration());
        var foreignDevice = (await ReadDevicesAsync(client, foreign)).Single();
        var owned = await ReadDevicesAsync(client, caller);
        var current = owned.Single(device => device.IsCurrentDevice);
        var other = owned.Single(device => !device.IsCurrentDevice);
        var deleteRoute = Devices + $"DeleteDeviceById/{other.DeviceId}";

        using var bearerOnly = await SendAsync(client, HttpMethod.Delete, deleteRoute, caller);
        Assert.AreEqual(HttpStatusCode.BadRequest, bearerOnly.StatusCode);
        Assert.IsTrue(bearerOnly.Headers.Contains(DeviceSessionConstants.NonceHeader));
        using var wrongKey = await SendProofAsync(client, targetKey, HttpMethod.Delete, deleteRoute, caller);
        Assert.AreEqual(HttpStatusCode.Unauthorized, wrongKey.StatusCode);
        await AssertTokenStatusAsync(client, target, HttpStatusCode.OK);

        using var currentDelete = await SendProofAsync(client, callerKey, HttpMethod.Delete,
            Devices + $"DeleteDeviceById/{current.DeviceId}", caller);
        Assert.AreEqual(HttpStatusCode.Conflict, currentDelete.StatusCode);
        using var foreignDelete = await SendProofAsync(client, callerKey, HttpMethod.Delete,
            Devices + $"DeleteDeviceById/{foreignDevice.DeviceId}", caller);
        using var missingDelete = await SendProofAsync(client, callerKey, HttpMethod.Delete,
            Devices + $"DeleteDeviceById/{Guid.NewGuid()}", caller);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignDelete.StatusCode);
        Assert.AreEqual(foreignDelete.StatusCode, missingDelete.StatusCode);

        using var deleted = await SendProofAsync(client, callerKey, HttpMethod.Delete, deleteRoute, caller);
        Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.AreEqual(current.DeviceId, (await ReadDevicesAsync(client, caller)).Single().DeviceId);
        await AssertTokenStatusAsync(client, target, HttpStatusCode.Unauthorized);
        await AssertTokenStatusAsync(client, foreign, HttpStatusCode.OK);
        using var refresh = await SendProofAsync(client, targetKey, HttpMethod.Post, Auth + "Refresh", cookie: targetCookie);
        Assert.AreEqual(HttpStatusCode.Unauthorized, refresh.StatusCode);

        await using var connection = new SqlConnection(_connectionString);
        var remaining = await connection.QuerySingleAsync<int>("""
            SELECT (SELECT COUNT(*) FROM dbo.Device WHERE Id = @DeviceId)
                + (SELECT COUNT(*) FROM dbo.DeviceSession WHERE Id = @SessionId)
                + (SELECT COUNT(*) FROM dbo.DeviceSessionRefreshToken WHERE DeviceSessionId = @SessionId);
            """, new { other.DeviceId, SessionId = SessionId(target) });
        Assert.AreEqual(0, remaining);
        var userId = await connection.QuerySingleAsync<Guid>(
            "SELECT UserId FROM dbo.Device WHERE Id = @Id;", new { Id = current.DeviceId });
        var removed = (await SecurityActionTestData.ReadAsync(connection, userId))
            .Single(action => action.Type == SecurityActionType.DeviceRemoval);
        Assert.AreEqual(other.DeviceId, removed.DeviceId);
    }


    [TestMethod]
    public async Task SelectedLogoutRequiresBearerBoundProofAndPreservesUnselectedSessionsAndTheCookie()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var callerKey = new DeviceProofSigner(_clock);
        using var firstKey = new DeviceProofSigner(_clock);
        using var secondKey = new DeviceProofSigner(_clock);
        using var foreignKey = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        var (caller, callerCookie) = await SignInAsync(client, callerKey, credentials);
        var (first, _) = await SignInAsync(client, firstKey, credentials, login: true);
        var (second, _) = await SignInAsync(client, secondKey, credentials, login: true);
        var (foreign, _) = await SignInAsync(client, foreignKey, NewRegistration());
        var firstId = SessionId(first);
        var body = new SessionsLogoutRequest
        {
            SessionIds = [firstId, SessionId(second), firstId, Guid.NewGuid(), SessionId(foreign)]
        };
        var route = Auth + "LogoutBySessionIds";

        using var challenge = await SendAsync(client, HttpMethod.Post, route, caller, body: body);
        Assert.AreEqual(HttpStatusCode.BadRequest, challenge.StatusCode);
        var nonce = challenge.Headers.GetValues(DeviceSessionConstants.NonceHeader).Single();
        var url = new Uri(client.BaseAddress!, route);
        var wrongBearerProof = callerKey.Sign(url, nonce, new AuthenticationHeaderValue("Bearer", first));
        using var rejected = await SendAsync(client, HttpMethod.Post, route, caller, proof: wrongBearerProof, body: body);
        Assert.AreEqual(HttpStatusCode.Unauthorized, rejected.StatusCode);
        await AssertTokenStatusAsync(client, first, HttpStatusCode.OK);

        var validProof = callerKey.Sign(url, nonce, new AuthenticationHeaderValue("Bearer", caller));
        using var result = await SendAsync(client, HttpMethod.Post, route, caller, callerCookie, validProof, body);
        Assert.AreEqual(HttpStatusCode.NoContent, result.StatusCode);
        Assert.IsFalse(result.Headers.Contains("Set-Cookie"));
        await AssertTokenStatusAsync(client, first, HttpStatusCode.Unauthorized);
        await AssertTokenStatusAsync(client, second, HttpStatusCode.Unauthorized);
        await AssertTokenStatusAsync(client, caller, HttpStatusCode.OK);
        await AssertTokenStatusAsync(client, foreign, HttpStatusCode.OK);

        using var replayed = await SendAsync(client, HttpMethod.Post, route, caller, proof: validProof, body: body);
        Assert.AreEqual(HttpStatusCode.Unauthorized, replayed.StatusCode);
    }


    [TestMethod]
    public async Task LogoutEverywhereRequiresAnExplicitEmptyListAndClearsTheRevokedCookie()
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: _clock);
        using var client = factory.CreateApiClient(prepareProof: false);
        using var callerKey = new DeviceProofSigner(_clock);
        using var otherKey = new DeviceProofSigner(_clock);
        using var foreignKey = new DeviceProofSigner(_clock);
        var credentials = NewRegistration();
        var (caller, cookie) = await SignInAsync(client, callerKey, credentials);
        var (other, _) = await SignInAsync(client, otherKey, credentials, login: true);
        var (foreign, _) = await SignInAsync(client, foreignKey, NewRegistration());
        var route = Auth + "LogoutBySessionIds";

        using var missing = await SendAsync(client, HttpMethod.Post, route, caller, body: new { });
        using var nullIds = await SendAsync(client, HttpMethod.Post, route, caller, body: new { SessionIds = (Guid[]?)null });
        Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, nullIds.StatusCode);
        Assert.IsFalse(missing.Headers.Contains(DeviceSessionConstants.NonceHeader));
        Assert.IsFalse(nullIds.Headers.Contains(DeviceSessionConstants.NonceHeader));
        await AssertTokenStatusAsync(client, caller, HttpStatusCode.OK);
        await AssertTokenStatusAsync(client, other, HttpStatusCode.OK);

        using var result = await SendProofAsync(client, callerKey, HttpMethod.Post, route, caller, cookie,
            new SessionsLogoutRequest { SessionIds = [] });
        Assert.AreEqual(HttpStatusCode.NoContent, result.StatusCode);
        StringAssert.StartsWith(result.Headers.GetValues("Set-Cookie").Single(), cookie.Split('=')[0] + "=;");
        await AssertTokenStatusAsync(client, caller, HttpStatusCode.Unauthorized);
        await AssertTokenStatusAsync(client, other, HttpStatusCode.Unauthorized);
        await AssertTokenStatusAsync(client, foreign, HttpStatusCode.OK);

        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(3, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.Device;"));
        Assert.AreEqual(1, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.DeviceSessionRefreshToken;"));
    }


    private static RegistrationRequest NewRegistration()
    {
        return new RegistrationRequest
        {
            EmailAddress = $"device-{Guid.NewGuid():N}@example.com",
            Username = Guid.NewGuid().ToString("N"),
            PasswordSHA512 = RandomNumberGenerator.GetBytes(64),
            Language = "EN_US"
        };
    }


    private static async Task<(string Access, string Cookie)> SignInAsync(HttpClient client, DeviceProofSigner signer,
        RegistrationRequest credentials, bool login = false)
    {
        using var response = await SendProofAsync(client, signer, HttpMethod.Post, Auth + (login ? "Login" : "Register"),
            body: credentials);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        return (auth.AccessToken, response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
    }


    private static async Task<IReadOnlyList<DeviceResponse>> ReadDevicesAsync(HttpClient client, string access)
    {
        using var response = await SendAsync(client, HttpMethod.Get, Devices + "GetOwnDevicesList", access);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = await response.Content.ReadFromJsonAsync<UserDevicesResponse>();
        Assert.IsNotNull(result);
        return result.Devices;
    }


    private static async Task AssertTokenStatusAsync(HttpClient client, string token, HttpStatusCode expected)
    {
        using var response = await SendAsync(client, HttpMethod.Get, Auth + "ValidateToken", token);
        Assert.AreEqual(expected, response.StatusCode);
    }


    private static Guid SessionId(string access)
    {
        return Guid.Parse(new JsonWebToken(access).GetClaim(JwtConstants.SessionClaimType).Value);
    }


    private static async Task<HttpResponseMessage> SendProofAsync(HttpClient client, DeviceProofSigner signer, HttpMethod method,
        string route, string? access = null, string? cookie = null, object? body = null)
    {
        using var challenge = await SendAsync(client, method, route, access, cookie, body: body);
        Assert.AreEqual(HttpStatusCode.BadRequest, challenge.StatusCode, await challenge.Content.ReadAsStringAsync());
        var proof = signer.Sign(new Uri(client.BaseAddress!, route), challenge.Headers.GetValues(DeviceSessionConstants.NonceHeader).Single(),
            access is null ? null : new AuthenticationHeaderValue("Bearer", access), method.Method);
        return await SendAsync(client, method, route, access, cookie, proof, body);
    }


    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string route,
        string? access = null, string? cookie = null, string? proof = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, route);
        request.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        if (access is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        }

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

        return await client.SendAsync(request);
    }
}
