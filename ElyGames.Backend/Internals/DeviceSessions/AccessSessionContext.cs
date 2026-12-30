using System.Globalization;
using System.Security.Claims;
using ElyGames.Backend.Constants;

namespace ElyGames.Backend.Internals.DeviceSessions;

internal sealed record AccessSessionContext(Guid UserId, Guid SessionId, UserRole Role, int CredentialVersion)
{
    public static AccessSessionContext? Read(ClaimsPrincipal? principal)
    {
        if (principal is null
            || !Guid.TryParse(principal.FindFirst(JwtConstants.SubjectClaimType)?.Value, out var userId)
            || userId == Guid.Empty
            || !Guid.TryParse(principal.FindFirst(JwtConstants.SessionClaimType)?.Value, out var sessionId)
            || sessionId == Guid.Empty
            || !Enum.TryParse<UserRole>(principal.FindFirst(JwtConstants.RoleClaimType)?.Value, out var role)
            || !Enum.IsDefined(role) || role == UserRole.BannedUser
            || !int.TryParse(principal.FindFirst(JwtConstants.CredentialVersionClaimType)?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var version))
        {
            return null;
        }

        return new(userId, sessionId, role, version);
    }
}
