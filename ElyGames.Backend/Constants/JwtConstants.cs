using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ElyGames.Backend.Constants;

public static class JwtConstants
{
    public const string SectionName = "Jwt";
    public const string SubjectClaimType = JwtRegisteredClaimNames.Sub;
    public const string SessionClaimType = "sid";
    public const string RoleClaimType = "role";
    public const string CredentialVersionClaimType = "cv";
    public const string SigningAlgorithm = SecurityAlgorithms.HmacSha256;
    public const int MinimumSigningKeyLengthBytes = 32;
    public const int DefaultAccessTokenLifetimeMinutes = 15;

    public static readonly TimeSpan ClockSkew = TimeSpan.Zero;
}
