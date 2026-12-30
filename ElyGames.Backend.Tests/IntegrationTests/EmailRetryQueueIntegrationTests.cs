using System.Globalization;
using System.Text;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using ElyGames.Backend.Tests.Fakes;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class EmailRetryQueueIntegrationTests
{
    private readonly ManualEmailRetryClock _clock = new();
    private string _connectionString = string.Empty;
    private string _keyRingPath = string.Empty;
    private string _logDirectory = string.Empty;
    private ElyGamesApiFactory? _factory;


    [TestInitialize]
    public async Task InitializeAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
        _keyRingPath = Path.Combine(Path.GetTempPath(), "ElyGamesEmailRetryTests", Guid.NewGuid().ToString("N"));
        _logDirectory = _keyRingPath + "-logs";
        _factory = new ElyGamesApiFactory(_connectionString, clock: _clock, keyRingPath: _keyRingPath,
            logDirectory: _logDirectory);
        using var client = _factory.CreateApiClient();
    }


    [TestCleanup]
    public async Task CleanUpAsync()
    {
        try
        {
            if (_factory is not null)
            {
                await _factory.DisposeAsync();
            }

            if (_connectionString.Length > 0)
            {
                await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
            }
        }
        finally
        {
            if (Directory.Exists(_keyRingPath))
            {
                Directory.Delete(_keyRingPath, recursive: true);
            }

            if (Directory.Exists(_logDirectory))
            {
                Directory.Delete(_logDirectory, recursive: true);
            }
        }
    }


    [TestMethod]
    public async Task FailedMessageWaitsThenRetriesFiveTimesWithTheSameRenderedPayload()
    {
        var email = CreateEmail();
        var sender = _factory!.EmailSender;
        sender.FailingRecipient = email.RecipientAddress;
        sender.FailureKind = EmailDeliveryFailureKind.Temporary;
        sender.FailureReason = EmailDeliveryFailureReason.SmtpRejected;
        sender.SmtpStatusCode = 450;
        sender.FailureMessage = "Raw SMTP diagnostic with private-account-data.";

        await SendAsync(email);
        var item = AssertSingle(await ReadQueueAsync());
        Assert.IsNull(item.UserId);
        Assert.IsNull(item.ExpiresAt);
        Assert.AreEqual(0, item.RetryCount);
        Assert.AreEqual(_clock.GetUtcNow().AddMinutes(5), item.NextAttemptAt);
        Assert.IsFalse(Encoding.UTF8.GetString(item.ProtectedMessage).Contains(email.HtmlBody, StringComparison.Ordinal));

        _clock.Advance(TimeSpan.FromMinutes(4));
        var early = await ProcessNextAsync();
        Assert.AreEqual(TimeSpan.FromMinutes(1), early.Delay);
        Assert.HasCount(1, sender.GetAttempts(email.RecipientAddress));
        _clock.Advance(TimeSpan.FromMinutes(1));

        for (var retry = 1; retry <= 5; retry++)
        {
            await ProcessNextAsync();
            var pending = await ReadQueueAsync();
            if (retry < 5)
            {
                var current = AssertSingle(pending);
                Assert.AreEqual(item.Id, current.Id);
                Assert.AreEqual(retry, current.RetryCount);
                Assert.AreEqual(_clock.GetUtcNow().AddMinutes(5), current.NextAttemptAt);
                _clock.Advance(TimeSpan.FromMinutes(5));
            }
            else
            {
                Assert.IsEmpty(pending);
            }
        }

        var attempts = sender.GetAttempts(email.RecipientAddress);
        Assert.HasCount(6, attempts);
        Assert.IsTrue(attempts.All(attempt => attempt.MessageId == email.MessageId
            && attempt.Subject == email.Subject && attempt.HtmlBody == email.HtmlBody));

        var initial = ReadEvents(LoggingConstants.EmailDeliveryFailureEventId).Single();
        Assert.AreEqual("Warn", initial.GetProperty("level").GetString());
        Assert.AreEqual("Queued", initial.GetProperty("outcome").GetString());
        var retries = ReadEvents(LoggingConstants.EmailRetryFailureEventId);
        Assert.HasCount(EmailRetryConstants.MaximumRetries, retries);
        for (var index = 0; index < retries.Length; index++)
        {
            var entry = retries[index];
            var terminal = index == retries.Length - 1;
            Assert.AreEqual("Warn", entry.GetProperty("level").GetString());
            Assert.AreEqual(item.Id, Guid.Parse(entry.GetProperty("retryId").GetString()!));
            Assert.AreEqual((index + 1).ToString(CultureInfo.InvariantCulture), entry.GetProperty("attempt").ToString());
            Assert.AreEqual("5", entry.GetProperty("maximumAttempts").ToString());
            Assert.AreEqual("450", entry.GetProperty("smtpStatusCode").ToString());
            Assert.AreEqual("SmtpRejected", entry.GetProperty("failureReason").GetString());
            Assert.AreEqual(terminal ? "RetryLimitReached" : "Rescheduled", entry.GetProperty("outcome").GetString());
            if (!terminal)
            {
                var next = DateTimeOffset.ParseExact(entry.GetProperty("nextAttemptAt").GetString()!, "O",
                    CultureInfo.InvariantCulture);
                Assert.AreEqual(item.NextAttemptAt.AddMinutes(5 * (index + 1)), next);
            }
        }

        foreach (var entry in retries.Prepend(initial))
        {
            var json = entry.GetRawText();
            Assert.IsFalse(json.Contains(email.RecipientAddress, StringComparison.Ordinal));
            Assert.IsFalse(json.Contains(email.Subject, StringComparison.Ordinal));
            Assert.IsFalse(json.Contains("private link", StringComparison.Ordinal));
            Assert.IsFalse(json.Contains(sender.FailureMessage, StringComparison.Ordinal));
        }
    }


    [TestMethod]
    public async Task TransportOutagePausesTheWorkerAndAnExpiredMessageIsDiscarded()
    {
        var email = CreateEmail(_clock.GetUtcNow().AddMinutes(11));
        var sender = _factory!.EmailSender;
        sender.FailingRecipient = email.RecipientAddress;
        sender.FailureKind = EmailDeliveryFailureKind.TransportUnavailable;
        await SendAsync(email);

        _clock.Advance(TimeSpan.FromMinutes(5));
        var outage = await ProcessNextAsync();
        Assert.AreEqual((TimeSpan.FromMinutes(5), true), outage);
        Assert.HasCount(2, sender.GetAttempts(email.RecipientAddress));
        Assert.HasCount(1, await ReadQueueAsync());

        _clock.Advance(TimeSpan.FromMinutes(6));
        await ProcessNextAsync();
        Assert.IsEmpty(await ReadQueueAsync());
        Assert.HasCount(2, sender.GetAttempts(email.RecipientAddress));
        var removed = ReadEvents(LoggingConstants.EmailRetryQueuePrunedEventId).Single();
        Assert.AreEqual("1", removed.GetProperty("expiredCount").ToString());
        Assert.AreEqual("0", removed.GetProperty("exhaustedCount").ToString());
    }


    [TestMethod]
    public async Task ConcurrentEnqueueEvictsTheOldestWaitingMessagesAndKeepsTheActiveLease()
    {
        await using var connection = new SqlConnection(_connectionString);
        var now = _clock.GetUtcNow();
        var rows = (await connection.QueryAsync<EmailRetryQueueItem>("""
            WITH [Numbers] AS (
                SELECT TOP (100) ROW_NUMBER() OVER (ORDER BY [object_id]) AS [Number]
                FROM sys.all_objects
            )
            INSERT INTO [dbo].[EmailRetryQueueItem]
                ([Id], [ProtectedMessage], [CreatedAt], [LastTriedSendingAt], [NextAttemptAt],
                 [RetryCount], [LeaseId], [LeaseExpiresAt])
            OUTPUT INSERTED.*
            SELECT NEWID(), 0x0102, DATEADD(second, -CAST([Number] AS int), @Now), @Now, DATEADD(minute, 5, @Now),
                0, CASE WHEN [Number] = 100 THEN NEWID() END,
                CASE WHEN [Number] = 100 THEN DATEADD(minute, 1, @Now) END
            FROM [Numbers];
            """, new { Now = now })).OrderBy(item => item.CreatedAt).ToArray();
        Assert.HasCount(100, rows);

        var added = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => InsertThroughQueueAsync(now)));
        var pending = await ReadQueueAsync();
        var ids = pending.Select(item => item.Id).ToHashSet();

        Assert.HasCount(100, pending);
        Assert.Contains(rows[0].Id, ids);
        Assert.IsTrue(rows.Skip(1).Take(3).All(item => !ids.Contains(item.Id)));
        Assert.IsTrue(rows.Skip(4).All(item => ids.Contains(item.Id)));
        Assert.IsTrue(added.All(ids.Contains));
        var removed = ReadEvents(LoggingConstants.EmailRetryQueuePrunedEventId);
        Assert.HasCount(3, removed);
        Assert.IsTrue(removed.All(entry => entry.GetProperty("evictedCount").ToString() == "1"));
    }


    [TestMethod]
    public async Task ExpiredLeaseCanBeReclaimedAndTheOldOwnerCannotDeleteIt()
    {
        var email = CreateEmail();
        _factory!.EmailSender.FailingRecipient = email.RecipientAddress;
        _factory.EmailSender.FailureKind = EmailDeliveryFailureKind.Temporary;
        await SendAsync(email);

        _clock.Advance(EmailRetryConstants.RetryInterval);
        await using var scope = _factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IEmailRetryQueueRepository>();
        var first = await repository.TryClaimNextAsync(_clock.GetUtcNow(), CancellationToken.None);
        Assert.IsNotNull(first);
        Assert.IsNotNull(first.LeaseId);
        Assert.IsNull(await repository.TryClaimNextAsync(_clock.GetUtcNow(), CancellationToken.None));

        _clock.Advance(EmailRetryConstants.LeaseDuration);
        var recovered = await repository.TryClaimNextAsync(_clock.GetUtcNow(), CancellationToken.None);
        Assert.IsNotNull(recovered);
        Assert.AreEqual(first.Id, recovered.Id);
        Assert.AreNotEqual(first.LeaseId, recovered.LeaseId);
        Assert.AreEqual(2, recovered.RetryCount);

        Assert.IsFalse(await repository.RescheduleClaimAsync(first.Id, first.LeaseId.Value, _clock.GetUtcNow(),
            CancellationToken.None));
        Assert.IsFalse(await repository.DeleteClaimAsync(first.Id, first.LeaseId.Value, CancellationToken.None));
        Assert.AreEqual(recovered.LeaseId, AssertSingle(await ReadQueueAsync()).LeaseId);
    }


    [TestMethod]
    public async Task HostedWorkerRecoversAndSendsAProtectedEmailAfterRestart()
    {
        var email = CreateEmail();
        _factory!.EmailSender.FailingRecipient = email.RecipientAddress;
        _factory.EmailSender.FailureKind = EmailDeliveryFailureKind.Temporary;
        await SendAsync(email);
        Assert.HasCount(1, await ReadQueueAsync());

        await _factory.DisposeAsync();
        _clock.Advance(EmailRetryConstants.RetryInterval);
        _factory = new ElyGamesApiFactory(_connectionString, enableEmailRetryWorker: true,
            clock: _clock, keyRingPath: _keyRingPath);
        var sent = new TaskCompletionSource<Email>(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.EmailSender.BeforeSendAsync = (delivered, _) =>
        {
            sent.TrySetResult(delivered);
            return Task.CompletedTask;
        };
        using var client = _factory.CreateApiClient();

        var delivered = await sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(email.MessageId, delivered.MessageId);
        Assert.AreEqual(email.RecipientAddress, delivered.RecipientAddress);
        Assert.AreEqual(email.Subject, delivered.Subject);
        Assert.AreEqual(email.HtmlBody, delivered.HtmlBody);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while ((await ReadQueueAsync()).Length != 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }


    private static Email CreateEmail(DateTimeOffset? expiresAt = null)
    {
        return new Email
        {
            RecipientAddress = "person@example.com",
            Subject = "Account notification",
            HtmlBody = "<p>A rendered message with a private link.</p>",
            ExpiresAt = expiresAt
        };
    }


    private static EmailRetryQueueItem AssertSingle(EmailRetryQueueItem[] rows)
    {
        Assert.HasCount(1, rows);
        return rows[0];
    }


    private async Task SendAsync(Email email)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(email, CancellationToken.None);
    }


    private async Task<(TimeSpan Delay, bool PauseForTransportFailure)> ProcessNextAsync()
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IEmailRetryQueueService>().ProcessNextAsync(CancellationToken.None);
    }


    private async Task<Guid> InsertThroughQueueAsync(DateTimeOffset now)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IEmailRetryQueueRepository>();
        var id = Guid.NewGuid();
        var accepted = await repository.TryEnqueueAsync(new EmailRetryQueueItem
        {
            Id = id,
            ProtectedMessage = [1, 2],
            CreatedAt = now,
            LastTriedSendingAt = now,
            NextAttemptAt = now.AddMinutes(5)
        }, CancellationToken.None);
        Assert.IsTrue(accepted);
        return id;
    }


    private async Task<EmailRetryQueueItem[]> ReadQueueAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        return (await connection.QueryAsync<EmailRetryQueueItem>("SELECT * FROM [dbo].[EmailRetryQueueItem];")).ToArray();
    }


    private JsonElement[] ReadEvents(int eventId)
    {
        var expected = eventId.ToString(CultureInfo.InvariantCulture);
        return Directory.EnumerateFiles(_logDirectory, "elygames-*.ndjson")
            .SelectMany(File.ReadLines)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
            .Where(entry => entry.TryGetProperty("eventId", out var value) && value.ToString() == expected)
            .ToArray();
    }
}
