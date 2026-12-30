using System.Net.Http.Headers;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.DeviceSessions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;

namespace ElyGames.Backend.Services.Core;

public sealed class DeviceProofHttpHandlerService : IDeviceProofHttpHandlerService
{
    private readonly IDeviceProofService _proofs;
    private readonly DeviceSessionOptions _options;


    public DeviceProofHttpHandlerService(IDeviceProofService proofs, DeviceSessionOptions options)
    {
        _proofs = proofs;
        _options = options;
    }




    public (DeviceProof? Proof, IActionResult? Failure) Read(HttpContext context, bool requireBearer = false)
    {
        var request = context.Request;
        string? accessToken = null;
        if (requireBearer)
        {
            if (!AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var bearer)
                || !string.Equals(bearer.Scheme, JwtBearerDefaults.AuthenticationScheme, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(bearer.Parameter))
            {
                return (null, new UnauthorizedResult());
            }

            accessToken = bearer.Parameter;
        }

        if (!request.Headers.TryGetValue("Origin", out var origin) || origin.Count != 1
            || !string.Equals(origin[0], _options.BrowserOrigin, StringComparison.Ordinal))
        {
            return (null, new StatusCodeResult(StatusCodes.Status403Forbidden));
        }

        if (request.Headers.TryGetValue(DeviceSessionConstants.ProofHeader, out var header) && header.Count != 1)
        {
            return (null, new UnauthorizedResult());
        }

        var result = _proofs.Validate(header.Count == 1 ? header[0] : null, request.Method, request.Path, accessToken);
        if (result.Nonce is { } nonce)
        {
            context.Response.Headers[DeviceSessionConstants.NonceHeader] = nonce;
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "A fresh device proof is required."
            };
            problem.Extensions["error"] = "use_dpop_nonce";
            return (null, new BadRequestObjectResult(problem));
        }

        return result.Proof is { } proof ? (proof, null) : (null, new UnauthorizedResult());
    }
}
