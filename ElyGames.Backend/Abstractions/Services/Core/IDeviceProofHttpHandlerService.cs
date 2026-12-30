using ElyGames.Backend.Internals.DeviceSessions;
using Microsoft.AspNetCore.Mvc;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IDeviceProofHttpHandlerService
{
    (DeviceProof? Proof, IActionResult? Failure) Read(HttpContext context, bool requireBearer = false);
}
