namespace ElyGames.Backend.Responses.Devices;

public sealed record UserDevicesResponse(IReadOnlyList<DeviceResponse> Devices);
