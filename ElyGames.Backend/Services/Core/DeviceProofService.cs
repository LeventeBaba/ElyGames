using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.DeviceSessions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace ElyGames.Backend.Services.Core;

public sealed class DeviceProofService : IDeviceProofService
{
    private readonly DeviceSessionOptions _options;
    private readonly TimeProvider _clock;
    private readonly ITimeLimitedDataProtector _nonceProtector;


    public DeviceProofService(DeviceSessionOptions options, TimeProvider clock, IDataProtectionProvider protection)
    {
        _options = options;
        _clock = clock;
        _nonceProtector = protection.CreateProtector("ElyGames.DeviceProof.Nonce.v1").ToTimeLimitedDataProtector();
    }




    public DeviceProofValidationResult Validate(string? header, string method, PathString path, string? accessToken = null)
    {
        var target = new Uri(_options.PublicApiBaseUrl, (path.Value ?? string.Empty).TrimStart('/')).AbsoluteUri;
        var nonceScope = method + "\n" + target;
        if (string.IsNullOrEmpty(header))
        {
            return Challenge(nonceScope);
        }

        if (header.Length > DeviceSessionConstants.MaxProofLength)
        {
            return new();
        }

        try
        {
            var parts = header.Split('.');
            if (parts.Length != 3)
            {
                return new();
            }

            using var headerJson = JsonDocument.Parse(Decode(parts[0]));
            using var payloadJson = JsonDocument.Parse(Decode(parts[1]));
            var jose = headerJson.RootElement;
            var payload = payloadJson.RootElement;
            if (!HasUniqueProperties(jose) || !HasUniqueProperties(payload)
                || ReadString(jose, "typ") != "dpop+jwt" || ReadString(jose, "alg") != "ES256"
                || jose.TryGetProperty("crit", out _) || jose.TryGetProperty("b64", out _)
                || !jose.TryGetProperty("jwk", out var key) || !HasUniqueProperties(key)
                || ReadString(key, "kty") != "EC" || ReadString(key, "crv") != "P-256"
                || key.TryGetProperty("d", out _))
            {
                return new();
            }

            var x = ReadString(key, "x");
            var y = ReadString(key, "y");
            var signature = Decode(parts[2]);
            if (x is null || y is null || signature.Length != 64)
            {
                return new();
            }

            var xBytes = Decode(x);
            var yBytes = Decode(y);
            if (xBytes.Length != 32 || yBytes.Length != 32)
            {
                return new();
            }

            using var publicKey = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = xBytes, Y = yBytes }
            });
            if (!publicKey.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature,
                    HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                || ReadString(payload, "htm") != method || ReadString(payload, "htu") != target
                || ReadString(payload, "jti") is not { Length: > 0 and <= DeviceSessionConstants.MaxProofIdLength } proofId
                || !payload.TryGetProperty("iat", out var timestamp) || timestamp.ValueKind != JsonValueKind.Number
                || !timestamp.TryGetInt64(out var issuedSeconds))
            {
                return new();
            }

            var now = _clock.GetUtcNow();
            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(issuedSeconds);
            var expiresAt = issuedAt + DeviceSessionConstants.ProofLifetime;
            if (expiresAt <= now || issuedAt > now + DeviceSessionConstants.ProofClockTolerance)
            {
                return new();
            }

            if (accessToken is not null)
            {
                var hash = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(accessToken)));
                if (ReadString(payload, "ath") != hash)
                {
                    return new();
                }
            }

            if (!HasValidNonce(ReadString(payload, "nonce"), nonceScope))
            {
                return Challenge(nonceScope);
            }

            // RFC 7638 canonical members for a P-256 public JWK.
            var canonical = $$"""{"crv":"P-256","kty":"EC","x":"{{x}}","y":"{{y}}"}""";
            var thumbprint = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
            var replayKey = SHA256.HashData(Encoding.UTF8.GetBytes(WebEncoders.Base64UrlEncode(thumbprint) + "." + proofId));
            return new(new DeviceProof(thumbprint, replayKey, expiresAt));
        }
        catch (Exception exception) when (exception is JsonException or CryptographicException or FormatException or ArgumentException)
        {
            return new();
        }
    }


    private DeviceProofValidationResult Challenge(string nonceScope)
    {
        var random = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(DeviceSessionConstants.SecretSize));
        return new(Nonce: _nonceProtector.Protect(nonceScope + "\n" + random, DeviceSessionConstants.ProofLifetime));
    }


    private bool HasValidNonce(string? nonce, string nonceScope)
    {
        if (nonce is not { Length: > 0 and <= 1024 })
        {
            return false;
        }

        try
        {
            var payload = _nonceProtector.Unprotect(nonce);
            return payload.StartsWith(nonceScope + "\n", StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return false;
        }
    }


    private bool HasUniqueProperties(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var fields = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().All(property => fields.Add(property.Name));
    }


    private string? ReadString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }


    private byte[] Decode(string value)
    {
        var decoded = WebEncoders.Base64UrlDecode(value);
        return WebEncoders.Base64UrlEncode(decoded) == value ? decoded : throw new FormatException("Invalid proof encoding.");
    }
}
