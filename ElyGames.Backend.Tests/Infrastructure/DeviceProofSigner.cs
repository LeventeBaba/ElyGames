using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace ElyGames.Backend.Tests.Infrastructure;

internal sealed class DeviceProofSigner : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly TimeProvider _clock;
    private readonly string _header;


    public byte[] Thumbprint { get; }


    public DeviceProofSigner(TimeProvider clock)
    {
        _clock = clock;
        var parameters = _key.ExportParameters(false);
        var x = WebEncoders.Base64UrlEncode(parameters.Q.X!);
        var y = WebEncoders.Base64UrlEncode(parameters.Q.Y!);
        _header = Encode(new { typ = "dpop+jwt", alg = "ES256", jwk = new { kty = "EC", crv = "P-256", x, y } });
        var canonical = $$"""{"crv":"P-256","kty":"EC","x":"{{x}}","y":"{{y}}"}""";
        Thumbprint = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }




    public string Sign(Uri target, string? nonce, AuthenticationHeaderValue? bearer = null,
        string method = "POST", string? proofId = null, DateTimeOffset? issuedAt = null)
    {
        var payload = new Dictionary<string, object>
        {
            ["jti"] = proofId ?? Guid.NewGuid().ToString("N"),
            ["htm"] = method,
            ["htu"] = target.GetLeftPart(UriPartial.Path),
            ["iat"] = (issuedAt ?? _clock.GetUtcNow()).ToUnixTimeSeconds()
        };
        if (nonce is not null)
        {
            payload["nonce"] = nonce;
        }

        if (bearer?.Parameter is { } accessToken)
        {
            payload["ath"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(accessToken)));
        }

        var signingInput = _header + "." + Encode(payload);
        lock (_key)
        {
            var signature = _key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return signingInput + "." + WebEncoders.Base64UrlEncode(signature);
        }
    }


    public void Dispose()
    {
        _key.Dispose();
    }


    private static string Encode<T>(T value)
    {
        return WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(value));
    }
}
