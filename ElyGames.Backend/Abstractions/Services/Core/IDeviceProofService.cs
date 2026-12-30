using ElyGames.Backend.Internals.DeviceSessions;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IDeviceProofService
{
    DeviceProofValidationResult Validate(string? header, string method, PathString path, string? accessToken = null);
}
