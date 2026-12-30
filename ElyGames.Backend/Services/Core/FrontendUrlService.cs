using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using Microsoft.Extensions.Options;

namespace ElyGames.Backend.Services.Core;

public sealed class FrontendUrlService : IFrontendUrlService
{
    private readonly FrontendOptions _options;


    public FrontendUrlService(IOptions<FrontendOptions> options)
    {
        _options = options.Value;
    }




    public Uri CreateEmailVerificationUrl(string code)
    {
        return CreateCodeUrl("EmailVerification", code);
    }


    public Uri CreatePasswordResetUrl(string code)
    {
        return CreateCodeUrl("PasswordReset", code);
    }


    private Uri CreateCodeUrl(string routeName, string code)
    {
        if (!Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var baseUrl)
            || baseUrl.Scheme != Uri.UriSchemeHttps || baseUrl.Host.Length == 0
            || baseUrl.UserInfo.Length != 0 || baseUrl.Query.Length != 0 || baseUrl.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Set Frontend:BaseUrl to an HTTPS base URL without credentials, a query, or a fragment.");
        }

        if (!_options.Routes.TryGetValue(routeName, out var route) || string.IsNullOrEmpty(route)
            || !route.StartsWith('/') || route.StartsWith("//", StringComparison.Ordinal)
            || route.IndexOfAny(['\\', '?', '#']) >= 0 || route.Any(char.IsControl))
        {
            throw new InvalidOperationException($"Set Frontend:Routes:{routeName} to a local frontend path.");
        }

        var url = new UriBuilder(baseUrl)
        {
            Path = baseUrl.AbsolutePath.TrimEnd('/') + route,
            Fragment = "code=" + Uri.EscapeDataString(code)
        };

        return url.Uri;
    }
}
