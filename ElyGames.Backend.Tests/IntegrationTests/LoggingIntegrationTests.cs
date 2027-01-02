using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Responses.Logs;
using ElyGames.Backend.Tests.Fakes;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class LoggingIntegrationTests
{
    private const string StatusRoute = "/ElyGames/Log/GetLoggingStatus";
    private const string ListRoute = "/ElyGames/Log/GetLogList";
    private const string DownloadRoute = "/ElyGames/Log/GetLogByName";
    private const string PolicyRoute = "/ElyGames/Log/UpdateRetentionPolicy";
    private string _connectionString = string.Empty;
    private string _logDirectory = string.Empty;


    [TestInitialize]
    public async Task SetUpAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _logDirectory = Path.Combine(Path.GetTempPath(), "ElyGamesIntegration", "LogTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_logDirectory);
    }


    [TestMethod]
    public async Task SuperAdminCanListAndDownloadOnlyDailyLogFiles()
    {
        var utcToday = new DateTimeOffset(DateTime.UtcNow.Date);
        var clock = new FakeTimeProvider(utcToday);
        var older = DateFileName(utcToday.AddDays(-2));
        var newer = DateFileName(utcToday.AddDays(-1));
        var directoryName = DateFileName(utcToday.AddDays(-3));
        const string contents = "{\"level\":\"Error\",\"message\":\"Test entry\"}\n";
        await File.WriteAllTextAsync(Path.Combine(_logDirectory, older), contents);
        await File.WriteAllTextAsync(Path.Combine(_logDirectory, newer), "");
        await File.WriteAllTextAsync(Path.Combine(_logDirectory, "notes.ndjson"), "unrelated");
        Directory.CreateDirectory(Path.Combine(_logDirectory, directoryName));

        await using var factory = new ElyGamesApiFactory(_connectionString, clock: clock, logDirectory: _logDirectory);
        using var client = factory.CreateApiClient();
        var (admin, superAdmin) = await CreateTokensAsync(factory.Services);
        var download = $"{DownloadRoute}?logName={Uri.EscapeDataString(older)}";
        var policy = new { automaticDeletionEnabled = true, retentionPeriod = "14.00:00:00" };
        foreach (var (token, expected) in new (string?, HttpStatusCode)[]
        {
            (null, HttpStatusCode.Unauthorized),
            (admin, HttpStatusCode.Forbidden)
        })
        {
            using var blockedList = await SendAsync(client, HttpMethod.Get, ListRoute, token);
            using var blockedDownload = await SendAsync(client, HttpMethod.Get, download, token);
            using var blockedUpdate = await SendAsync(client, HttpMethod.Put, PolicyRoute, token, policy);
            Assert.AreEqual(expected, blockedList.StatusCode);
            Assert.AreEqual(expected, blockedDownload.StatusCode);
            Assert.AreEqual(expected, blockedUpdate.StatusCode);
        }

        await WaitUntilAsync(() => File.Exists(Path.Combine(_logDirectory, DateFileName(utcToday))));
        using var list = await SendAsync(client, HttpMethod.Get, ListRoute, superAdmin);
        Assert.AreEqual(HttpStatusCode.OK, list.StatusCode);
        var names = await list.Content.ReadFromJsonAsync<LogListResponse>();
        Assert.IsNotNull(names);
        CollectionAssert.AreEqual(new[] { DateFileName(utcToday), newer, older }, names.LogNames.ToArray());

        using var file = await SendAsync(client, HttpMethod.Get, download, superAdmin);
        Assert.AreEqual(HttpStatusCode.OK, file.StatusCode);
        Assert.AreEqual("application/x-ndjson", file.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        Assert.AreEqual(older, file.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.IsTrue(file.Headers.CacheControl?.NoStore == true);
        Assert.AreEqual(contents, await file.Content.ReadAsStringAsync());

        using var malformed = await SendAsync(client, HttpMethod.Get, $"{DownloadRoute}?logName=notes.ndjson", superAdmin);
        using var nested = await SendAsync(client, HttpMethod.Get,
            $"{DownloadRoute}?logName={Uri.EscapeDataString($"nested/{older}")}", superAdmin);
        using var directory = await SendAsync(client, HttpMethod.Get, $"{DownloadRoute}?logName={directoryName}", superAdmin);
        using var absent = await SendAsync(client, HttpMethod.Get,
            $"{DownloadRoute}?logName={DateFileName(utcToday.AddDays(-4))}", superAdmin);
        Assert.AreEqual(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, nested.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, directory.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, absent.StatusCode);
    }


    [TestCleanup]
    public async Task CleanUpAsync()
    {
        try
        {
            if (_connectionString.Length > 0)
            {
                await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
            }
        }
        finally
        {
            if (_logDirectory.Length > 0 && Directory.Exists(_logDirectory))
            {
                Directory.Delete(_logDirectory, recursive: true);
            }
        }
    }


    [TestMethod]
    public async Task SuperAdminStatusReportsStructuredServerErrorsAndIgnoresClientErrors()
    {
        var clock = new ManualEmailRetryClock();
        await using var factory = new ElyGamesApiFactory(_connectionString, clock: clock, logDirectory: _logDirectory);
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(LoggingProbeController).Assembly)));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var anonymous = await RequestStatusAsync(client);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var invalid = await client.GetAsync("/LoggingProbe/BadRequest");
        using var banned = await client.GetAsync("/LoggingProbe/Banned");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, banned.StatusCode);

        var email = new Email
        {
            RecipientAddress = "warning@example.com",
            Subject = "Test subject",
            HtmlBody = "<p>Pending email</p>"
        };
        factory.EmailSender.FailingRecipient = email.RecipientAddress;
        factory.EmailSender.FailureKind = EmailDeliveryFailureKind.Temporary;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(email, CancellationToken.None);
            clock.Advance(EmailRetryConstants.RetryInterval);
            await scope.ServiceProvider.GetRequiredService<IEmailRetryQueueService>().ProcessNextAsync(CancellationToken.None);
        }

        var (admin, superAdmin) = await CreateTokensAsync(host.Services);
        using var adminOnly = await RequestStatusAsync(client, admin);
        Assert.AreEqual(HttpStatusCode.Forbidden, adminOnly.StatusCode);
        using var before = await RequestStatusAsync(client, superAdmin);
        Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);
        var healthy = await before.Content.ReadFromJsonAsync<LoggingStatusResponse>();
        Assert.IsNotNull(healthy);
        Assert.IsTrue(healthy.AutomaticDeletionEnabled);
        Assert.AreEqual(TimeSpan.FromDays(7), healthy.RetentionPeriod);
        Assert.IsEmpty(healthy.ServerErrorLogNames);

        using var thrown = await client.GetAsync("/LoggingProbe/Throw");
        using var explicitError = await client.GetAsync("/LoggingProbe/ServerError?secret=ignored-query");
        Assert.AreEqual(HttpStatusCode.InternalServerError, thrown.StatusCode);
        Assert.AreEqual(HttpStatusCode.InternalServerError, explicitError.StatusCode);
        Assert.IsFalse((await thrown.Content.ReadAsStringAsync()).Contains("Private detail", StringComparison.Ordinal));

        var currentFile = Directory.EnumerateFiles(_logDirectory, "elygames-*.ndjson")
            .Single(path => File.ReadAllText(path).Contains("LoggingProbeController", StringComparison.Ordinal));
        var contents = await File.ReadAllTextAsync(currentFile);
        StringAssert.Contains(contents, "Email retry ");
        Assert.IsFalse(contents.Contains("Private detail", StringComparison.Ordinal));
        Assert.IsFalse(contents.Contains("ignored-query", StringComparison.Ordinal));
        var errors = contents.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
            .Where(entry => entry.GetProperty("level").GetString() == "Error").ToArray();
        Assert.HasCount(2, errors);
        var exception = errors.Single(entry => entry.TryGetProperty("exceptionType", out _));
        Assert.AreEqual(typeof(InvalidOperationException).FullName, exception.GetProperty("exceptionType").GetString());
        StringAssert.Contains(exception.GetProperty("stackTrace").GetString(), nameof(LoggingProbeController));
        Assert.IsFalse(string.IsNullOrEmpty(exception.GetProperty("traceId").GetString()));
        var status = errors.Single(entry => entry.TryGetProperty("statusCode", out _));
        Assert.AreEqual("500", status.GetProperty("statusCode").GetString());
        Assert.AreEqual("LoggingProbe/ServerError", status.GetProperty("route").GetString());

        var olderFile = Path.Combine(_logDirectory, DateFileName(DateTimeOffset.UtcNow.AddDays(-1)));
        await File.WriteAllTextAsync(olderFile, """{"level":"Critical","message":"An older error"}""" + "\n");
        using var response = await RequestStatusAsync(client, superAdmin);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<LoggingStatusResponse>();
        Assert.IsNotNull(report);
        Assert.IsGreaterThanOrEqualTo(2, report.LogFileCount);
        CollectionAssert.AreEqual(new[] { Path.GetFileName(currentFile), Path.GetFileName(olderFile) },
            report.ServerErrorLogNames.ToArray());
    }


    [TestMethod]
    public async Task QuietUtcRolloverCreatesTheNewFileAndDeletesOnlyFullyExpiredDays()
    {
        var beforeMidnight = new DateTimeOffset(2025, 1, 8, 23, 50, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(beforeMidnight);
        var expiredAtStartup = Path.Combine(_logDirectory, DateFileName(beforeMidnight.AddDays(-8)));
        var expiresAtMidnight = Path.Combine(_logDirectory, DateFileName(beforeMidnight.AddDays(-7)));
        var stillRetained = Path.Combine(_logDirectory, DateFileName(beforeMidnight.AddDays(-6)));
        var unrelated = Path.Combine(_logDirectory, "notes.ndjson");
        var malformedName = Path.Combine(_logDirectory, "elygames-2025-1-01.ndjson");
        foreach (var path in new[] { expiredAtStartup, expiresAtMidnight, stillRetained, unrelated, malformedName })
        {
            await File.WriteAllTextAsync(path, "");
        }

        await using var factory = new ElyGamesApiFactory(_connectionString, clock: clock, logDirectory: _logDirectory);
        using var client = factory.CreateApiClient();
        var firstFile = Path.Combine(_logDirectory, DateFileName(beforeMidnight));
        await WaitUntilAsync(() => File.Exists(firstFile) && !File.Exists(expiredAtStartup));
        Assert.IsTrue(File.Exists(expiresAtMidnight));

        clock.Advance(TimeSpan.FromMinutes(10));
        var nextFile = Path.Combine(_logDirectory, DateFileName(clock.GetUtcNow()));
        await WaitUntilAsync(() => File.Exists(nextFile) && !File.Exists(expiresAtMidnight));
        Assert.AreEqual(0, new FileInfo(nextFile).Length);
        Assert.IsTrue(File.Exists(stillRetained));
        Assert.IsTrue(File.Exists(firstFile));
        Assert.IsTrue(File.Exists(unrelated));
        Assert.IsTrue(File.Exists(malformedName));
    }


    [TestMethod]
    public async Task UpdatingRetentionKeepsFilesUntilTheNextUtcRollover()
    {
        var beforeMidnight = new DateTimeOffset(2025, 1, 8, 23, 50, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(beforeMidnight);
        var expiresAtStartup = Path.Combine(_logDirectory, DateFileName(beforeMidnight.AddDays(-8)));
        var expiresUnderNewPolicy = Path.Combine(_logDirectory, DateFileName(beforeMidnight.AddDays(-3)));
        await File.WriteAllTextAsync(expiresAtStartup, "");
        await File.WriteAllTextAsync(expiresUnderNewPolicy, "");

        await using var factory = new ElyGamesApiFactory(_connectionString, clock: clock, logDirectory: _logDirectory);
        using var client = factory.CreateApiClient();
        var (_, superAdmin) = await CreateTokensAsync(factory.Services);
        await WaitUntilAsync(() => !File.Exists(expiresAtStartup));

        foreach (var invalid in new object[]
        {
            new { automaticDeletionEnabled = true, retentionPeriod = "1.00:00:00" },
            new { automaticDeletionEnabled = true, retentionPeriod = "365.00:00:01" },
            new { automaticDeletionEnabled = true, retentionPeriod = "1.00:00:01.5" },
            new { retentionPeriod = "7.00:00:00" }
        })
        {
            using var rejected = await SendAsync(client, HttpMethod.Put, PolicyRoute, superAdmin, invalid);
            Assert.AreEqual(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        using var update = await SendAsync(client, HttpMethod.Put, PolicyRoute, superAdmin,
            new { automaticDeletionEnabled = true, retentionPeriod = "1.00:00:01" });
        Assert.AreEqual(HttpStatusCode.NoContent, update.StatusCode);
        Assert.IsTrue(File.Exists(expiresUnderNewPolicy));
        using var response = await RequestStatusAsync(client, superAdmin);
        var status = await response.Content.ReadFromJsonAsync<LoggingStatusResponse>();
        Assert.IsNotNull(status);
        Assert.AreEqual(TimeSpan.FromDays(1) + TimeSpan.FromSeconds(1), status.RetentionPeriod);
        Assert.IsTrue(File.Exists(expiresUnderNewPolicy));

        clock.Advance(TimeSpan.FromMinutes(10));
        var currentFile = Path.Combine(_logDirectory, DateFileName(clock.GetUtcNow()));
        await WaitUntilAsync(() => File.Exists(currentFile) && !File.Exists(expiresUnderNewPolicy));
        Assert.IsTrue(File.Exists(Path.Combine(_logDirectory, DateFileName(beforeMidnight))));
    }


    [TestMethod]
    public async Task ADisabledPolicySurvivesRestartAndKeepsExpiredFiles()
    {
        await using (var original = new ElyGamesApiFactory(_connectionString))
        {
            using var client = original.CreateApiClient();
            var (_, superAdmin) = await CreateTokensAsync(original.Services);
            using var update = await SendAsync(client, HttpMethod.Put, PolicyRoute, superAdmin,
                new { automaticDeletionEnabled = false, retentionPeriod = "365.00:00:00" });
            Assert.AreEqual(HttpStatusCode.NoContent, update.StatusCode);
        }

        var now = new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var expired = Path.Combine(_logDirectory, DateFileName(now.AddDays(-400)));
        await File.WriteAllTextAsync(expired, "");
        var clock = new FakeTimeProvider(now);
        await using var restarted = new ElyGamesApiFactory(_connectionString, clock: clock, logDirectory: _logDirectory);
        using var newClient = restarted.CreateApiClient();
        await using var scope = restarted.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILoggingService>();
        await service.MaintainDailyFilesAsync(now, CancellationToken.None);
        var status = await service.GetStatusAsync(CancellationToken.None);

        Assert.IsFalse(status.AutomaticDeletionEnabled);
        Assert.AreEqual(TimeSpan.FromDays(365), status.RetentionPeriod);
        Assert.IsTrue(File.Exists(expired));
        Assert.IsTrue(File.Exists(Path.Combine(_logDirectory, DateFileName(now))));
    }


    private async Task<(string Admin, string SuperAdmin)> CreateTokensAsync(IServiceProvider services)
    {
        await using var connection = new SqlConnection(_connectionString);
        await using var scope = services.CreateAsyncScope();
        var roles = new[] { UserRole.Admin, UserRole.SuperAdmin };
        var result = new string[roles.Length];
        for (var index = 0; index < roles.Length; index++)
        {
            var userId = Guid.NewGuid();
            await connection.ExecuteAsync("""
                INSERT INTO [dbo].[User] ([Id], [Email], [Username], [PasswordHash], [PasswordSalt], [Role], [Language])
                VALUES (@Id, @Email, @Username, 0x00, 0x00, @Role, @Language);
                """, new { Id = userId, Email = $"{userId:N}@example.com", Username = userId.ToString("N"), Role = (byte)roles[index], Language = (byte)Language.EN_US });
            await SecurityActionTestData.SeedRegistrationAsync(connection, userId, DateTimeOffset.UtcNow, isVerified: true);
            result[index] = await SessionTestTokens.IssueAsync(services, userId, roles[index]);
        }

        return (result[0], result[1]);
    }


    private static string DateFileName(DateTimeOffset time)
    {
        return "elygames-" + time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".ndjson";
    }


    private static Task<HttpResponseMessage> RequestStatusAsync(HttpClient client, string? token = null)
    {
        return SendAsync(client, HttpMethod.Get, StatusRoute, token);
    }


    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string route,
        string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, route);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }


    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }
}
