using ElyGames.Backend.Constants;
using Microsoft.IdentityModel.Tokens;

namespace ElyGames.Backend.Internals.Auth;

public sealed class JwtOptions
{
    private JwtOptions(string issuer, string audience, SymmetricSecurityKey signingKey, TimeSpan accessTokenLifetime)
    {
        Issuer = issuer;
        Audience = audience;
        SigningKey = signingKey;
        AccessTokenLifetime = accessTokenLifetime;
    }


    public string Issuer { get; }
    public string Audience { get; }
    public SymmetricSecurityKey SigningKey { get; }
    public TimeSpan AccessTokenLifetime { get; }


    public static JwtOptions Load(IConfiguration configuration)
    {
        var section = configuration.GetRequiredSection(JwtConstants.SectionName);
        var issuer = section["Issuer"];
        var audience = section["Audience"];
        var encodedKey = section["Key"];

        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException("Set Jwt:Issuer and Jwt:Audience before starting the backend.");
        }

        if (string.IsNullOrWhiteSpace(encodedKey))
        {
            throw new InvalidOperationException("Set Jwt:Key before starting the backend.");
        }

        byte[] keyBytes;

        try
        {
            keyBytes = Convert.FromBase64String(encodedKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Jwt:Key must be Base64 encoded.");
        }

        if (keyBytes.Length < JwtConstants.MinimumSigningKeyLengthBytes)
        {
            throw new InvalidOperationException(
                $"Jwt:Key must contain at least {JwtConstants.MinimumSigningKeyLengthBytes} bytes before Base64 encoding.");
        }

        var lifetimeMinutes = section.GetValue("AccessTokenLifetimeMinutes", JwtConstants.DefaultAccessTokenLifetimeMinutes);

        if (lifetimeMinutes <= 0)
        {
            throw new InvalidOperationException("Jwt:AccessTokenLifetimeMinutes must be greater than zero.");
        }

        return new JwtOptions(issuer, audience, new SymmetricSecurityKey(keyBytes), TimeSpan.FromMinutes(lifetimeMinutes));
    }
}
