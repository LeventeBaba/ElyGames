using Microsoft.AspNetCore.Diagnostics;

namespace ElyGames.Backend.Middleware;

public sealed class ServerErrorLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ServerErrorLoggingMiddleware> _logger;


    public ServerErrorLoggingMiddleware(RequestDelegate next, ILogger<ServerErrorLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }




    public async Task InvokeAsync(HttpContext context)
    {
        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["BeaverTraceId"] = context.TraceIdentifier,
            ["BeaverHttpMethod"] = context.Request.Method
        });

        await _next(context);

        // The exception handler already logs exception-backed server errors.
        if (context.Response.StatusCode is >= 500 and <= 599 && context.Features.Get<IExceptionHandlerFeature>() is null)
        {
            var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            _logger.LogError("HTTP request returned a server error. Status {StatusCode}, route {BeaverRoute}.",
                context.Response.StatusCode, route);
        }
    }
}
