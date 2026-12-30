using ElyGames.Backend.Constants;

namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed class DeviceSessionOptions
{
    public required Uri PublicApiBaseUrl { get; init; }
    public required string BrowserOrigin { get; init; }
    public required TimeSpan IdleLifetime { get; init; }
    public required TimeSpan AbsoluteLifetime { get; init; }
    public required TimeSpan InactiveDeviceRetention { get; init; }
    public required int DeviceLimit { get; init; }
    public required int RefreshTokenLimit { get; init; }


    public static DeviceSessionOptions Load(IConfiguration configuration)
    {
        var section = configuration.GetSection(DeviceSessionConstants.SectionName);
        if (!Uri.TryCreate(section["PublicApiBaseUrl"], UriKind.Absolute, out var api) || api.Scheme != "https"
            || api.UserInfo.Length != 0 || api.Query.Length != 0 || api.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Set DeviceSessions:PublicApiBaseUrl to the public HTTPS API base URL.");
        }

        var idleDays = section.GetValue("IdleDays", DeviceSessionConstants.DefaultIdleDays);
        var absoluteDays = section.GetValue("AbsoluteDays", DeviceSessionConstants.DefaultAbsoluteDays);
        var inactiveDays = section.GetValue("InactiveDeviceDays", DeviceSessionConstants.DefaultInactiveDeviceDays);
        var deviceLimit = section.GetValue("DeviceLimit", DeviceSessionConstants.DefaultDeviceLimit);
        var refreshLimit = section.GetValue("RefreshTokenLimit", DeviceSessionConstants.DefaultRefreshTokenLimit);
        if (idleDays < 1 || absoluteDays < idleDays || absoluteDays > 365 || inactiveDays is < 1 or > 365
            || deviceLimit is < 1 or > 100 || refreshLimit is < 2 or > 32768)
        {
            throw new InvalidOperationException("DeviceSessions contains an invalid lifetime or capacity.");
        }

        return new DeviceSessionOptions
        {
            PublicApiBaseUrl = new Uri(api.AbsoluteUri.TrimEnd('/') + "/"),
            BrowserOrigin = api.GetLeftPart(UriPartial.Authority),
            IdleLifetime = TimeSpan.FromDays(idleDays),
            AbsoluteLifetime = TimeSpan.FromDays(absoluteDays),
            InactiveDeviceRetention = TimeSpan.FromDays(inactiveDays),
            DeviceLimit = deviceLimit,
            RefreshTokenLimit = refreshLimit
        };
    }
}
