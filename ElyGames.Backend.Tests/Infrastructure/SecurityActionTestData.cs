using Dapper;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Models;
using Microsoft.Data.SqlClient;

namespace ElyGames.Backend.Tests.Infrastructure;

internal static class SecurityActionTestData
{
    public static async Task<Guid> SeedAccountAsync(
        SqlConnection connection, string emailAddress, string username, string? publicUsername, UserRole role, Language language)
    {
        var userId = Guid.NewGuid();
        await connection.ExecuteAsync("""
            INSERT INTO dbo.[User] (Id, Email, Username, PublicUsername, PasswordHash, PasswordSalt, [Role], [Language])
            VALUES (@UserId, @EmailAddress, @Username, @PublicUsername, 0x01, 0x02, @Role, @Language);
            """, new { UserId = userId, EmailAddress = emailAddress, Username = username, PublicUsername = publicUsername,
                Role = (byte)role, Language = (byte)language });
        await SeedRegistrationAsync(connection, userId, DateTimeOffset.UtcNow, role == UserRole.VerifiedUser);
        return userId;
    }


    public static Task SeedRegistrationAsync(
        SqlConnection connection, Guid userId, DateTimeOffset registeredAtUtc, bool isVerified)
    {
        return connection.ExecuteAsync("""
            INSERT INTO dbo.UserSecurityAction (Id, UserId, [Type], OccurredAtUtc)
            VALUES (NEWID(), @UserId, @Registration, @AtUtc);
            IF @IsVerified = 1
                INSERT INTO dbo.UserSecurityAction (Id, UserId, [Type], OccurredAtUtc)
                VALUES (NEWID(), @UserId, @EmailVerification, @AtUtc);
            """, new
        {
            UserId = userId,
            AtUtc = registeredAtUtc,
            IsVerified = isVerified,
            Registration = (byte)SecurityActionType.Registration,
            EmailVerification = (byte)SecurityActionType.EmailVerification
        });
    }


    public static Task<IEnumerable<UserSecurityAction>> ReadAsync(SqlConnection connection, Guid userId)
    {
        return connection.QueryAsync<UserSecurityAction>("""
            SELECT Id, UserId, [Type], OccurredAtUtc, Description, DeviceId
            FROM dbo.UserSecurityAction WHERE UserId = @UserId ORDER BY OccurredAtUtc, Id;
            """, new { UserId = userId });
    }
}
