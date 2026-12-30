using System.Data.Common;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Models;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class EmailRetryQueueRepository : IEmailRetryQueueRepository
{
    private const string DeleteExpiredOrExhausted = """
        DECLARE @Removed TABLE ([Expired] bit NOT NULL);
        DELETE FROM [dbo].[EmailRetryQueueItem]
        OUTPUT CASE WHEN DELETED.[ExpiresAt] <= @Now THEN 1 ELSE 0 END INTO @Removed ([Expired])
        WHERE ([LeaseExpiresAt] IS NULL OR [LeaseExpiresAt] <= @Now)
            AND ([ExpiresAt] <= @Now OR [RetryCount] >= @MaximumRetries);
        DECLARE @ExpiredCount int, @ExhaustedCount int;
        SELECT @ExpiredCount = COUNT(CASE WHEN [Expired] = 1 THEN 1 END),
            @ExhaustedCount = COUNT(CASE WHEN [Expired] = 0 THEN 1 END)
        FROM @Removed;
        """;

    private readonly IUnitOfWork _uow;
    private readonly ILogger<EmailRetryQueueRepository> _logger;


    public EmailRetryQueueRepository(IUnitOfWork uow, ILogger<EmailRetryQueueRepository> logger)
    {
        _uow = uow;
        _logger = logger;
    }




    public async Task<bool> TryEnqueueAsync(EmailRetryQueueItem item, CancellationToken cancellationToken)
    {
        const string sql = """
            IF @UserId IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM [dbo].[User] WITH (UPDLOCK, HOLDLOCK, INDEX([PK_User])) WHERE [Id] = @UserId
            )
            BEGIN
                SELECT CAST(0 AS bit), 0, 0, 0;
                RETURN;
            END;
            """ + "\n" + DeleteExpiredOrExhausted + "\n" + """
            DECLARE @EvictedCount int = 0;
            DECLARE @ToDrop int = (SELECT COUNT(*) FROM [dbo].[EmailRetryQueueItem] WITH (HOLDLOCK)) - @Capacity + 1;
            IF @ToDrop > 0
            BEGIN
                IF (SELECT COUNT(*) FROM [dbo].[EmailRetryQueueItem]
                    WHERE [LeaseExpiresAt] IS NULL OR [LeaseExpiresAt] <= @Now) < @ToDrop
                BEGIN
                    SELECT CAST(0 AS bit), @ExpiredCount, @ExhaustedCount, @EvictedCount;
                    RETURN;
                END;

                WITH [Oldest] AS (
                    SELECT TOP (@ToDrop) [Id]
                    FROM [dbo].[EmailRetryQueueItem]
                    WHERE [LeaseExpiresAt] IS NULL OR [LeaseExpiresAt] <= @Now
                    ORDER BY [CreatedAt], [Id]
                )
                DELETE FROM [Oldest];
                SET @EvictedCount = @@ROWCOUNT;
            END;

            INSERT INTO [dbo].[EmailRetryQueueItem]
                ([Id], [UserId], [ProtectedMessage], [CreatedAt], [LastTriedSendingAt], [NextAttemptAt], [ExpiresAt], [RetryCount])
            VALUES (@Id, @UserId, @ProtectedMessage, @Now, @LastTriedSendingAt, @NextAttemptAt, @ExpiresAt, 0);
            SELECT CAST(1 AS bit), @ExpiredCount, @ExhaustedCount, @EvictedCount;
            """;

        var parameters = new
        {
            item.Id,
            item.UserId,
            item.ProtectedMessage,
            Now = item.CreatedAt,
            item.LastTriedSendingAt,
            item.NextAttemptAt,
            item.ExpiresAt,
            MaximumRetries = EmailRetryConstants.MaximumRetries,
            Capacity = EmailRetryConstants.QueueCapacity
        };
        var (accepted, expired, exhausted, evicted) = await WithQueueLockAsync(connection =>
            connection.QuerySingleAsync<(bool, int, int, int)>(new CommandDefinition(sql, parameters,
                _uow.Transaction, cancellationToken: cancellationToken)), cancellationToken);
        LogPruned(expired, exhausted, evicted);
        return accepted;
    }


    public async Task<EmailRetryQueueItem?> TryClaimNextAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        const string sql = DeleteExpiredOrExhausted + "\n" + """
            SELECT @ExpiredCount, @ExhaustedCount;

            IF EXISTS (
                SELECT 1 FROM [dbo].[EmailRetryQueueItem] WHERE [LeaseExpiresAt] > @Now
            )
                RETURN;

            WITH [Next] AS (
                SELECT TOP (1) *
                FROM [dbo].[EmailRetryQueueItem]
                WHERE [NextAttemptAt] <= @Now
                ORDER BY [LastTriedSendingAt], [CreatedAt], [Id]
            )
            UPDATE [Next]
            SET [LeaseId] = @LeaseId, [LeaseExpiresAt] = @LeaseExpiresAt,
                [LastTriedSendingAt] = @Now, [RetryCount] = [RetryCount] + 1
            OUTPUT INSERTED.*;
            """;
        var parameters = new
        {
            Now = now,
            LeaseId = Guid.NewGuid(),
            LeaseExpiresAt = now.Add(EmailRetryConstants.LeaseDuration),
            MaximumRetries = EmailRetryConstants.MaximumRetries
        };
        var (item, expired, exhausted) = await WithQueueLockAsync(async connection =>
        {
            using var results = await connection.QueryMultipleAsync(
                new CommandDefinition(sql, parameters, _uow.Transaction, cancellationToken: cancellationToken));
            var (expiredCount, exhaustedCount) = await results.ReadSingleAsync<(int, int)>();
            var claimed = results.IsConsumed ? null : await results.ReadSingleOrDefaultAsync<EmailRetryQueueItem>();
            return (claimed, expiredCount, exhaustedCount);
        }, cancellationToken);
        LogPruned(expired, exhausted, evicted: 0);
        return item;
    }


    public async Task<DateTimeOffset?> GetNextWakeAtAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COALESCE(
                MIN(CASE WHEN [LeaseExpiresAt] > @Now THEN [LeaseExpiresAt] END),
                MIN(CASE WHEN [ExpiresAt] < [NextAttemptAt] THEN [ExpiresAt] ELSE [NextAttemptAt] END))
            FROM [dbo].[EmailRetryQueueItem];
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<DateTimeOffset?>(new CommandDefinition(sql,
            new { Now = now }, _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<bool> DeleteClaimAsync(Guid id, Guid leaseId, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM [dbo].[EmailRetryQueueItem] WHERE [Id] = @Id AND [LeaseId] = @LeaseId;
            SELECT @@ROWCOUNT;
            """;
        var affected = await WithQueueLockAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(sql,
            new { Id = id, LeaseId = leaseId }, _uow.Transaction, cancellationToken: cancellationToken)), cancellationToken);
        return affected == 1;
    }


    public async Task<bool> RescheduleClaimAsync(Guid id, Guid leaseId, DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[EmailRetryQueueItem]
            SET [NextAttemptAt] = @NextAttemptAt, [LeaseId] = NULL, [LeaseExpiresAt] = NULL
            WHERE [Id] = @Id AND [LeaseId] = @LeaseId;
            SELECT @@ROWCOUNT;
            """;
        var affected = await WithQueueLockAsync(connection => connection.ExecuteScalarAsync<int>(new CommandDefinition(sql,
            new { Id = id, LeaseId = leaseId, NextAttemptAt = nextAttemptAt }, _uow.Transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return affected == 1;
    }


    private void LogPruned(int expired, int exhausted, int evicted)
    {
        if (expired != 0 || exhausted != 0 || evicted != 0)
        {
            _logger.LogWarning(LoggingConstants.EmailRetryQueuePrunedEventId,
                "Removed undelivered emails from the retry queue. Expired {ExpiredCount}, exhausted {ExhaustedCount}, "
                + "evicted for capacity {EvictedCount}.", expired, exhausted, evicted);
        }
    }


    private async Task<T> WithQueueLockAsync<T>(
        Func<DbConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        const string lockSql = """
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock
                @Resource = N'ElyGames.EmailRetryQueue',
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 5000;
            SELECT @Result;
            """;

        await _uow.BeginTransactionAsync(cancellationToken: cancellationToken);
        try
        {
            var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
            var result = await connection.ExecuteScalarAsync<int>(new CommandDefinition(lockSql,
                transaction: _uow.Transaction, cancellationToken: cancellationToken));
            if (result < 0)
            {
                throw new InvalidOperationException($"Could not lock the email retry queue (result {result}).");
            }

            var value = await operation(connection);
            await _uow.CommitAsync(cancellationToken);
            return value;
        }
        catch
        {
            if (_uow.Transaction?.Connection is not null)
            {
                try
                {
                    await _uow.RollbackAsync();
                }
                catch (Exception exception)
                {
                    _logger.LogWarning("Could not roll back an email retry queue transaction ({ErrorType}).",
                        exception.GetType().Name);
                }
            }

            throw;
        }
    }
}
