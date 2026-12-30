using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Models;
using Dapper;

namespace ElyGames.Backend.Repositories;

public sealed class UserRepository : IUserRepository
{
    private static readonly int[] PasswordResetRoles =
        [(int)UserRole.VerifiedUser, (int)UserRole.Admin, (int)UserRole.SuperAdmin];

    private readonly IUnitOfWork _uow;


    public UserRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<bool> TryInsertAsync(User user, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(user.Role) || !Enum.IsDefined(user.Language))
        {
            throw new InvalidOperationException("The user has an unsupported role or language.");
        }

        // Lock the email key range until the conditional insert completes.
        const string sql = """
            INSERT INTO [dbo].[User]
            (
                [Id], [Email], [PasswordHash], [PasswordSalt], [Role], [RegisteredAt],
                [LastSuccessfulLoginAt], [VerifiedAt], [Language]
            )
            SELECT
                @Id, @Email, @PasswordHash, @PasswordSalt, @Role, @RegisteredAt,
                @LastSuccessfulLoginAt, @VerifiedAt, @Language
            WHERE NOT EXISTS
            (
                SELECT 1
                FROM [dbo].[User] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Email] = @Email
            );
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var rowsAffected = await connection.ExecuteAsync(new CommandDefinition(sql, user, _uow.Transaction,
            cancellationToken: cancellationToken));

        return rowsAffected == 1;
    }


    public async Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Id], [Email], [PasswordHash], [PasswordSalt], [Role], [RegisteredAt],
                [LastSuccessfulLoginAt], [VerifiedAt], [Language], [CredentialVersion]
            FROM [dbo].[User]
            WHERE [Email] = @Email;
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { Email = normalizedEmail };
        var user = await connection.QuerySingleOrDefaultAsync<User>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        if (user is not null && (!Enum.IsDefined(user.Role) || !Enum.IsDefined(user.Language)))
        {
            throw new InvalidOperationException("The stored user has an unsupported role or language.");
        }

        return user;
    }


    public async Task<UserRole?> TryUpdateLastSuccessfulLoginAsync(Guid userId, int credentialVersion, DateTimeOffset loggedInAt,
        CancellationToken cancellationToken)
    {
        const string sql = """
            DECLARE @UpdatedRoles TABLE ([Role] TINYINT NOT NULL);

            UPDATE [dbo].[User]
            SET [LastSuccessfulLoginAt] = @LoggedInAt
            OUTPUT INSERTED.[Role] INTO @UpdatedRoles ([Role])
            WHERE [Id] = @UserId
                AND [CredentialVersion] = @CredentialVersion
                AND (
                    ([Role] = @UnverifiedUser AND [VerifiedAt] IS NULL)
                    OR ([Role] IN (@VerifiedUser, @Admin, @SuperAdmin) AND [VerifiedAt] IS NOT NULL)
                );

            SELECT [Role] FROM @UpdatedRoles;
            """;

        var parameters = new
        {
            UserId = userId,
            LoggedInAt = loggedInAt,
            CredentialVersion = credentialVersion,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            VerifiedUser = (byte)UserRole.VerifiedUser,
            Admin = (byte)UserRole.Admin,
            SuperAdmin = (byte)UserRole.SuperAdmin
        };

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var updatedRole = await connection.QuerySingleOrDefaultAsync<byte?>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));

        return updatedRole is { } role ? (UserRole)role : null;
    }


    public async Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Email] AS [EmailAddress], [Language], [CredentialVersion]
            FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User]))
            WHERE [Id] = @UserId AND [Role] = @UnverifiedUser AND [VerifiedAt] IS NULL;
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { UserId = userId, UnverifiedUser = (byte)UserRole.UnverifiedUser };
        return await connection.QuerySingleOrDefaultAsync<EmailRecipient>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<bool> TryMarkEmailVerifiedAsync(
        Guid userId, DateTimeOffset verifiedAt, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[User]
            SET [Role] = @VerifiedUser, [VerifiedAt] = @VerifiedAt
            WHERE [Id] = @UserId AND [Role] = @UnverifiedUser AND [VerifiedAt] IS NULL;
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId,
            VerifiedAt = verifiedAt,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            VerifiedUser = (byte)UserRole.VerifiedUser
        };

        var affectedRows = await connection.ExecuteAsync(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        return affectedRows == 1;
    }


    public async Task<EmailRecipient?> TryLockPasswordResetUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Email] AS [EmailAddress], [Language], [CredentialVersion]
            FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User]))
            WHERE [Id] = @UserId AND [VerifiedAt] IS NOT NULL AND [Role] IN @EligibleRoles;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { UserId = userId, EligibleRoles = PasswordResetRoles };
        return await connection.QuerySingleOrDefaultAsync<EmailRecipient>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<DateTimeOffset?> UpdatePasswordAsync(Guid userId, byte[] passwordHash, byte[] passwordSalt,
        CancellationToken cancellationToken)
    {
        const string sql = """
            DECLARE @ChangedAt DATETIMEOFFSET(7) = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');

            UPDATE [dbo].[User]
            SET [PasswordHash] = @PasswordHash, [PasswordSalt] = @PasswordSalt,
                [CredentialVersion] = [CredentialVersion] + 1
            OUTPUT @ChangedAt
            WHERE [Id] = @UserId AND [VerifiedAt] IS NOT NULL AND [Role] IN @EligibleRoles;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new { UserId = userId, PasswordHash = passwordHash, PasswordSalt = passwordSalt, EligibleRoles = PasswordResetRoles };
        return await connection.QuerySingleOrDefaultAsync<DateTimeOffset?>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken)
    {
        const string candidateSql = """
            DECLARE @Now DATETIMEOFFSET(7) = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
            SELECT TOP (@BatchSize) u.[Id]
            FROM [dbo].[User] AS u
            WHERE u.[Role] = @UnverifiedUser AND u.[VerifiedAt] IS NULL
                AND u.[RegisteredAt] <= DATEADD(second, -@RetentionSeconds, @Now)
                AND NOT EXISTS (
                    SELECT 1 FROM [dbo].[VerificationCode] AS c
                    WHERE c.[UserId] = u.[Id] AND c.[ExpiresAt] > @Now
                )
            ORDER BY u.[RegisteredAt], u.[Id];
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            BatchSize = UserConstants.UnverifiedUserCleanupBatchSize,
            RetentionSeconds = (int)UserConstants.UnverifiedUserRetention.TotalSeconds,
            UnverifiedUser = (byte)UserRole.UnverifiedUser
        };

        var deletedCount = 0;
        while (true)
        {
            var candidates = await connection.QueryAsync<Guid>(new CommandDefinition(candidateSql, parameters,
                cancellationToken: cancellationToken));
            var batch = candidates.AsList();
            var deletedInBatch = 0;
            foreach (var userId in batch)
            {
                if (await TryDeleteExpiredUnverifiedUserAsync(userId, parameters.RetentionSeconds, cancellationToken))
                {
                    deletedInBatch++;
                }
            }

            deletedCount += deletedInBatch;
            if (batch.Count < parameters.BatchSize || deletedInBatch == 0)
            {
                return deletedCount;
            }
        }
    }


    private async Task<bool> TryDeleteExpiredUnverifiedUserAsync(
        Guid userId, int retentionSeconds, CancellationToken cancellationToken)
    {
        const string sql = """
            -- Take the same user-row lock used by verification and code issuance before reading the code table.
            IF EXISTS (
                SELECT 1 FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User]))
                WHERE [Id] = @UserId AND [Role] = @UnverifiedUser AND [VerifiedAt] IS NULL
                    AND [RegisteredAt] <= DATEADD(second, -@RetentionSeconds, SYSUTCDATETIME())
            )
            BEGIN
                DECLARE @Now DATETIMEOFFSET(7) = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
                IF NOT EXISTS (
                    SELECT 1 FROM [dbo].[VerificationCode] WHERE [UserId] = @UserId AND [ExpiresAt] > @Now
                )
                BEGIN
                    DELETE r FROM dbo.DeviceSessionRefreshToken AS r
                    JOIN dbo.DeviceSession AS s ON s.Id = r.DeviceSessionId
                    JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId;
                    DELETE s FROM dbo.DeviceSession AS s JOIN dbo.Device AS d ON d.Id = s.DeviceId WHERE d.UserId = @UserId;
                    DELETE FROM dbo.Device WHERE UserId = @UserId;
                    DELETE FROM [dbo].[EmailRetryQueueItem] WHERE [UserId] = @UserId;
                    DELETE FROM [dbo].[VerificationCode] WHERE [UserId] = @UserId;
                    DELETE FROM [dbo].[User] WHERE [Id] = @UserId;
                    SELECT CAST(1 AS bit);
                    RETURN;
                END;
            END;

            SELECT CAST(0 AS bit);
            """;
        await _uow.BeginTransactionAsync(cancellationToken: cancellationToken);
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId,
            RetentionSeconds = retentionSeconds,
            UnverifiedUser = (byte)UserRole.UnverifiedUser
        };
        var deleted = await connection.QuerySingleAsync<bool>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
        await _uow.CommitAsync(cancellationToken);
        return deleted;
    }
}
