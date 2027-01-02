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
    private static readonly int[] VerifiedRoles =
        [(int)UserRole.VerifiedUser, (int)UserRole.Admin, (int)UserRole.SuperAdmin];

    private readonly IUnitOfWork _uow;


    public UserRepository(IUnitOfWork uow)
    {
        _uow = uow;
    }




    public async Task<UserInsertStatus> TryInsertAsync(User user, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(user.Role) || !Enum.IsDefined(user.Language))
        {
            throw new InvalidOperationException("The user has an unsupported role or language.");
        }

        // Acquire uniqueness locks in username-then-email order for every registration.
        const string sql = """
            IF EXISTS (
                SELECT 1 FROM [dbo].[User] WITH (UPDLOCK, HOLDLOCK, INDEX([UQ_User_Username]))
                WHERE [Username] = @Username
            )
            BEGIN
                SELECT @DuplicateUsername;
                RETURN;
            END;

            IF EXISTS (
                SELECT 1 FROM [dbo].[User] WITH (UPDLOCK, HOLDLOCK, INDEX([UQ_User_Email]))
                WHERE [Email] = @Email
            )
            BEGIN
                SELECT @DuplicateEmail;
                RETURN;
            END;

            INSERT INTO [dbo].[User]
            (
                [Id], [Email], [Username], [PublicUsername], [PasswordHash], [PasswordSalt],
                [Role], [Language]
            )
            VALUES
            (
                @Id, @Email, @Username, @PublicUsername, @PasswordHash, @PasswordSalt,
                @Role, @Language
            );
            SELECT @Inserted;
            """;

        var transaction = _uow.Transaction ?? throw new InvalidOperationException("User registration requires an active transaction.");
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new DynamicParameters(user);
        parameters.Add(nameof(UserInsertStatus.DuplicateUsername), (byte)UserInsertStatus.DuplicateUsername);
        parameters.Add(nameof(UserInsertStatus.DuplicateEmail), (byte)UserInsertStatus.DuplicateEmail);
        parameters.Add(nameof(UserInsertStatus.Inserted), (byte)UserInsertStatus.Inserted);
        return (UserInsertStatus)await connection.QuerySingleAsync<byte>(new CommandDefinition(sql, parameters,
            transaction, cancellationToken: cancellationToken));
    }


    public async Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Id], [Email], [Username], [PublicUsername], [PasswordHash], [PasswordSalt], [Role],
                [Language], [CredentialVersion]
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


    public async Task<UserPrivateInfo?> FindPrivateInfoAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Email] AS [EmailAddress], [Username], [PublicUsername], [Role], [Language]
            FROM [dbo].[User]
            WHERE [Id] = @UserId;
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<UserPrivateInfo>(new CommandDefinition(sql, new { UserId = userId },
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<UserRole?> TryLockLoginEligibleUserAsync(
        Guid userId, int credentialVersion, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.[Role]
            FROM [dbo].[User] AS u WITH (UPDLOCK, INDEX([PK_User]))
            OUTER APPLY (
                SELECT TOP (1) 1 AS [Exists]
                FROM dbo.UserSecurityAction
                WHERE UserId = u.[Id] AND [Type] = @EmailVerification
            ) AS verification
            WHERE u.[Id] = @UserId
                AND u.[CredentialVersion] = @CredentialVersion
                AND (
                    (u.[Role] = @UnverifiedUser AND verification.[Exists] IS NULL)
                    OR (u.[Role] IN @EligibleRoles AND verification.[Exists] = 1)
                );
            """;

        var parameters = new
        {
            UserId = userId,
            CredentialVersion = credentialVersion,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            EligibleRoles = VerifiedRoles,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        };

        var transaction = _uow.Transaction ?? throw new InvalidOperationException("Checking login eligibility requires an active transaction.");
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var confirmedRole = await connection.QuerySingleOrDefaultAsync<byte?>(new CommandDefinition(sql, parameters,
            transaction, cancellationToken: cancellationToken));

        return confirmedRole is { } role ? (UserRole)role : null;
    }


    public async Task<EmailRecipient?> TryLockUnverifiedUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Email] AS [EmailAddress], [Language], [CredentialVersion]
            FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User]))
            WHERE [Id] = @UserId AND [Role] = @UnverifiedUser
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = @UserId AND [Type] = @EmailVerification
                );
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        };
        return await connection.QuerySingleOrDefaultAsync<EmailRecipient>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<bool> TryMarkEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE [dbo].[User]
            SET [Role] = @VerifiedUser
            WHERE [Id] = @UserId AND [Role] = @UnverifiedUser
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = @UserId AND [Type] = @EmailVerification
                );
            """;

        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId,
            EmailVerification = (byte)SecurityActionType.EmailVerification,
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
            WHERE [Id] = @UserId AND [Role] IN @EligibleRoles
                AND EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = @UserId AND [Type] = @EmailVerification
                );
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId, EligibleRoles = VerifiedRoles, EmailVerification = (byte)SecurityActionType.EmailVerification
        };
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
            WHERE [Id] = @UserId AND [Role] IN @EligibleRoles
                AND EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = @UserId AND [Type] = @EmailVerification
                );
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            UserId = userId, PasswordHash = passwordHash, PasswordSalt = passwordSalt, EligibleRoles = VerifiedRoles,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        };
        return await connection.QuerySingleOrDefaultAsync<DateTimeOffset?>(new CommandDefinition(sql, parameters,
            _uow.Transaction, cancellationToken: cancellationToken));
    }


    public async Task<int> DeleteExpiredUnverifiedUsersAsync(CancellationToken cancellationToken)
    {
        const string candidateSql = """
            DECLARE @Now DATETIMEOFFSET(7) = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
            SELECT TOP (@BatchSize) u.[Id]
            FROM [dbo].[User] AS u
            CROSS APPLY (
                SELECT TOP (1) a.OccurredAtUtc
                FROM dbo.UserSecurityAction AS a
                WHERE a.UserId = u.[Id] AND a.[Type] = @Registration
                ORDER BY a.OccurredAtUtc, a.Id
            ) AS registration
            WHERE u.[Role] = @UnverifiedUser
                AND registration.OccurredAtUtc <= DATEADD(second, -@RetentionSeconds, @Now)
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = u.[Id] AND [Type] = @EmailVerification
                )
                AND NOT EXISTS (
                    SELECT 1 FROM [dbo].[VerificationCode] AS c
                    WHERE c.[UserId] = u.[Id] AND c.[ExpiresAt] > @Now
                )
            ORDER BY registration.OccurredAtUtc, u.[Id];
            """;
        var connection = await _uow.GetOpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            BatchSize = UserConstants.UnverifiedUserCleanupBatchSize,
            RetentionSeconds = (int)UserConstants.UnverifiedUserRetention.TotalSeconds,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            Registration = (byte)SecurityActionType.Registration,
            EmailVerification = (byte)SecurityActionType.EmailVerification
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


    private Task<bool> TryDeleteExpiredUnverifiedUserAsync(
        Guid userId, int retentionSeconds, CancellationToken cancellationToken)
    {
        const string sql = """
            -- Take the same user-row lock used by verification and code issuance before reading the code table.
            IF EXISTS (
                SELECT 1 FROM [dbo].[User] WITH (UPDLOCK, INDEX([PK_User]))
                WHERE [Id] = @UserId AND [Role] = @UnverifiedUser
            )
            BEGIN
                DECLARE @Now DATETIMEOFFSET(7) = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');
                IF EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction
                    WHERE UserId = @UserId AND [Type] = @Registration
                        AND OccurredAtUtc <= DATEADD(second, -@RetentionSeconds, @Now)
                )
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.UserSecurityAction WHERE UserId = @UserId AND [Type] = @EmailVerification
                )
                AND NOT EXISTS (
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
                    DELETE FROM dbo.UserSecurityAction WHERE UserId = @UserId;
                    DELETE FROM [dbo].[User] WHERE [Id] = @UserId;
                    SELECT CAST(1 AS bit);
                    RETURN;
                END;
            END;

            SELECT CAST(0 AS bit);
            """;
        var parameters = new
        {
            UserId = userId,
            RetentionSeconds = retentionSeconds,
            UnverifiedUser = (byte)UserRole.UnverifiedUser,
            Registration = (byte)SecurityActionType.Registration,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        };
        return _uow.ExecuteInTransactionAsync(async token =>
        {
            var connection = await _uow.GetOpenConnectionAsync(token);
            return await connection.QuerySingleAsync<bool>(new CommandDefinition(sql, parameters,
                _uow.Transaction, cancellationToken: token));
        }, cancellationToken);
    }
}
