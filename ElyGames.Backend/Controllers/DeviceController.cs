using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Responses.Devices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ElyGames.Backend.Controllers;

[ApiController]
[Authorize]
[Route("ElyGames/[controller]")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DeviceController : ControllerBase
{
    private readonly IDeviceSessionService _sessions;
    private readonly IDeviceProofHttpHandlerService _deviceProofHttpHandlerService;


    public DeviceController(IDeviceSessionService sessions, IDeviceProofHttpHandlerService deviceProofHttpHandlerService)
    {
        _sessions = sessions;
        _deviceProofHttpHandlerService = deviceProofHttpHandlerService;
    }




    [HttpGet("GetOwnDevicesList")]
    [ProducesResponseType<UserDevicesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetOwnDevicesList(CancellationToken ct)
    {
        if (AccessSessionContext.Read(User) is not { } caller)
        {
            return Unauthorized();
        }

        return Ok(await _sessions.GetOwnDevicesAsync(caller.UserId, caller.SessionId, ct));
    }


    [HttpGet("GetSessionsByDeviceId/{deviceId:guid}")]
    [ProducesResponseType<IReadOnlyList<UserSessionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSessionsByDeviceId(Guid deviceId, CancellationToken ct)
    {
        if (AccessSessionContext.Read(User) is not { } caller)
        {
            return Unauthorized();
        }

        var sessions = await _sessions.GetOwnDeviceSessionsAsync(caller.UserId, deviceId, caller.SessionId, ct);
        return sessions is null ? NotFound() : Ok(sessions);
    }


    [HttpDelete("DeleteDeviceById/{deviceId:guid}")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteDeviceById(Guid deviceId, CancellationToken ct)
    {
        if (AccessSessionContext.Read(User) is not { } caller)
        {
            return Unauthorized();
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext, requireBearer: true);
        if (proof is null)
        {
            return failure!;
        }

        var result = await _sessions.DeleteOwnDeviceAsync(caller.UserId, caller.SessionId, deviceId, proof, ct);
        return result switch
        {
            DeviceDeletionStatus.Deleted => NoContent(),
            DeviceDeletionStatus.NotFound => NotFound(),
            DeviceDeletionStatus.CurrentDevice => Problem(title: "The current device cannot be deleted.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new InvalidOperationException($"Unexpected device deletion result: {result}.")
        };
    }
}
