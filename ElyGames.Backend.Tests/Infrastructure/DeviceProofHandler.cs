using System.Net;
using ElyGames.Backend.Constants;

namespace ElyGames.Backend.Tests.Infrastructure;

internal sealed class DeviceProofHandler : DelegatingHandler
{
    private readonly DeviceProofSigner _signer;


    public DeviceProofHandler(DeviceProofSigner signer)
    {
        _signer = signer;
    }




    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Post || request.RequestUri is not { } target ||
            target.AbsolutePath is not ("/ElyGames/Auth/Register" or "/ElyGames/Auth/Login" or "/ElyGames/Auth/VerifyEmail"))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        request.Headers.TryAddWithoutValidation("Origin", target.GetLeftPart(UriPartial.Authority));
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.BadRequest
            || !response.Headers.TryGetValues(DeviceSessionConstants.NonceHeader, out var nonces))
        {
            return response;
        }

        var nonce = nonces.Single();
        response.Dispose();
        using var retry = new HttpRequestMessage(request.Method, target);
        foreach (var header in request.Headers)
        {
            retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (request.Content is not null)
        {
            retry.Content = new ByteArrayContent(await request.Content.ReadAsByteArrayAsync(cancellationToken));
            foreach (var header in request.Content.Headers)
            {
                retry.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        retry.Headers.TryAddWithoutValidation(DeviceSessionConstants.ProofHeader, _signer.Sign(target, nonce,
            target.AbsolutePath.EndsWith("/VerifyEmail", StringComparison.Ordinal) ? request.Headers.Authorization : null));
        return await base.SendAsync(retry, cancellationToken);
    }
}
