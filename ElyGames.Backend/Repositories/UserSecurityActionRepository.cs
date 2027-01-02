using Dapper;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Repositories;

public sealed class UserSecurityActionRepository : IUserSecurityActionRepository
{
    private readonly IUnitOfWork _uow;


    public UserSecurityActionRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task InsertAsync(UserSecurityAction action, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO dbo.UserSecurityAction (Id, UserId, [Type], OccurredAtUtc, Description, DeviceId)
            VALUES (@Id, @UserId, @Type, @OccurredAtUtc, @Description, @DeviceId);
            """;

        var transaction = _uow.Transaction
            ?? throw new InvalidOperationException("Recording a security action requires an active transaction.");
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, action, transaction, cancellationToken: cancellationToken));
    }


    public async Task<Guid[]> FindOversizedUserIdsAsync(Guid? afterUserId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (@BatchSize) UserId
            FROM dbo.UserSecurityAction
            WHERE @AfterUserId IS NULL OR UserId > @AfterUserId
            GROUP BY UserId
            HAVING COUNT_BIG(*) > @SoftLimit
                AND COUNT_BIG(CASE WHEN [Type] NOT IN (@Registration, @EmailVerification) THEN 1 END) > 0
            ORDER BY UserId;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var users = await connection.QueryAsync<Guid>(new CommandDefinition(sql, new
        {
            AfterUserId = afterUserId,
            BatchSize = UserSecurityActionConstants.CleanupUserBatchSize,
            SoftLimit = UserSecurityActionConstants.SoftLimitPerUser,
            Registration = (byte)SecurityActionType.Registration,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        }, _uow.Transaction, cancellationToken: cancellationToken));
        return users.ToArray();
    }


    public Task<int> TrimOldestAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            -- Use the same user-row lock as account changes and deletion.
            IF NOT EXISTS (
                SELECT 1 FROM dbo.[User] WITH (UPDLOCK, INDEX([PK_User])) WHERE Id = @UserId
            )
            BEGIN
                SELECT 0;
                RETURN;
            END;

            DECLARE @Excess bigint = (
                SELECT COUNT_BIG(*) FROM dbo.UserSecurityAction WHERE UserId = @UserId
            ) - @SoftLimit;

            IF @Excess <= 0
            BEGIN
                SELECT 0;
                RETURN;
            END;

            DECLARE @ToDelete int = CASE WHEN @Excess < @BatchSize THEN @Excess ELSE @BatchSize END;
            WITH oldest AS (
                SELECT TOP (@ToDelete) Id FROM dbo.UserSecurityAction
                WHERE UserId = @UserId AND [Type] NOT IN (@Registration, @EmailVerification)
                ORDER BY OccurredAtUtc, Id
            )
            DELETE FROM oldest;
            SELECT @@ROWCOUNT;
            """;

        return _uow.ExecuteInTransactionAsync(async token =>
        {
            var connection = await _uow.GetOpenConnectionAsync(token);
            return await connection.QuerySingleAsync<int>(new CommandDefinition(sql, new
            {
                UserId = userId,
                SoftLimit = UserSecurityActionConstants.SoftLimitPerUser,
                BatchSize = UserSecurityActionConstants.CleanupDeleteBatchSize,
                Registration = (byte)SecurityActionType.Registration,
                EmailVerification = (byte)SecurityActionType.EmailVerification
            }, _uow.Transaction, cancellationToken: token));
        }, cancellationToken);
    }
}
