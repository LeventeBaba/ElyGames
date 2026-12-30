using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.Auth;
using Microsoft.IdentityModel.Tokens;
using JsonWebTokenHandler = Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler;

namespace ElyGames.Backend.Services.Core;

public sealed class JwtService : IJwtService
{
    private readonly JwtOptions _jwtOptions;
    private readonly JsonWebTokenHandler _tokenHandler = new();
    private readonly SigningCredentials _signingCredentials;
    private readonly TimeProvider _clock;


    public JwtService(JwtOptions jwtOptions, TimeProvider clock)
    {
        _jwtOptions = jwtOptions;
        _clock = clock;
        _signingCredentials = new SigningCredentials(jwtOptions.SigningKey, JwtConstants.SigningAlgorithm);
    }




    public (string AccessToken, DateTimeOffset ExpiresAt) CreateAccessToken(Guid userId, Guid sessionId, UserRole role,
        int credentialVersion, DateTimeOffset sessionExpiresAt)
    {
        // JWT timestamps use whole seconds. Return the same expiration the token contains.
        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(_clock.GetUtcNow().ToUnixTimeSeconds());
        var tokenLimit = issuedAt.Add(_jwtOptions.AccessTokenLifetime);
        var limit = tokenLimit < sessionExpiresAt ? tokenLimit : sessionExpiresAt;
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(limit.ToUnixTimeSeconds());

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwtOptions.Issuer,
            Audience = _jwtOptions.Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _signingCredentials,
            Claims = new Dictionary<string, object>
            {
                [JwtConstants.SubjectClaimType] = userId.ToString("D"),
                [JwtConstants.SessionClaimType] = sessionId.ToString("D"),
                [JwtConstants.RoleClaimType] = role.ToString(),
                [JwtConstants.CredentialVersionClaimType] = credentialVersion
            }
        };

        return (_tokenHandler.CreateToken(descriptor), expiresAt);
    }
}
