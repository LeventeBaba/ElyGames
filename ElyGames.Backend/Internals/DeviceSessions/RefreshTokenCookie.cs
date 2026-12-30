namespace ElyGames.Backend.Internals.DeviceSessions;

internal static class RefreshTokenCookie
{
    private const string Name = "__Secure-ElyGamesRefresh";


    public static string? Read(HttpRequest request)
    {
        return request.Cookies[Name];
    }


    public static void Set(HttpResponse response, IssuedAuthSession session)
    {
        var options = CreateOptions();
        options.Expires = session.RefreshExpiresAt;
        response.Cookies.Append(Name, session.RefreshToken, options);
    }


    public static void Clear(HttpResponse response)
    {
        response.Cookies.Delete(Name, CreateOptions());
    }


    private static CookieOptions CreateOptions()
    {
        return new CookieOptions
        {
            Path = "/ElyGames/Auth",
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            IsEssential = true
        };
    }
}
