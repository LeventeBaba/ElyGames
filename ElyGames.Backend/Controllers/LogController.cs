using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.Logging;
using ElyGames.Backend.Requests.Logs;
using ElyGames.Backend.Responses.Logs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ElyGames.Backend.Controllers;

[ApiController]
[Route("ElyGames/[controller]")]
[Authorize(Roles = nameof(UserRole.SuperAdmin))]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class LogController : ControllerBase
{
    private readonly ILoggingService _loggingService;
    private readonly IRequestValidationService _requestValidationService;


    public LogController(ILoggingService loggingService, IRequestValidationService requestValidationService)
    {
        _loggingService = loggingService;
        _requestValidationService = requestValidationService;
    }




    [HttpGet("GetLoggingStatus")]
    [ProducesResponseType<LoggingStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetLoggingStatus(CancellationToken ct)
    {
        return Ok(await _loggingService.GetStatusAsync(ct));
    }


    [HttpGet("GetLogList")]
    [ProducesResponseType<LogListResponse>(StatusCodes.Status200OK)]
    public IActionResult GetLogList(CancellationToken ct)
    {
        return Ok(_loggingService.GetLogList(ct));
    }


    [HttpGet("GetLogByName")]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, LoggingConstants.FileContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IResult GetLogByName([FromQuery] string? logName, CancellationToken ct)
    {
        if (!FileLoggingOptions.TryParseFileName(logName, out var date))
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                detail: "Provide a log filename in the format elygames-yyyy-MM-dd.ndjson.");
        }

        if (_loggingService.OpenLog(date, ct) is not { } log)
        {
            return Results.NotFound();
        }

        Response.RegisterForDisposeAsync(log.Content);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.Stream(destination => StreamCopyOperation.CopyToAsync(log.Content, destination, log.Length, ct),
            LoggingConstants.FileContentType, fileDownloadName: logName);
    }


    [HttpPut("UpdateRetentionPolicy")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateRetentionPolicy(UpdateRetentionPolicyRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            var min = TimeSpan.FromSeconds(DataLengthConstants.LogRetentionMinSeconds);
            var max = TimeSpan.FromSeconds(DataLengthConstants.LogRetentionMaxSeconds);
            var errors = new Dictionary<string, string[]>
            {
                ["retentionPeriod"] = [$"Provide a whole-second duration between {min:c} and {max:c}."]
            };
            return ValidationProblem(new ValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
        }

        await _loggingService.UpdateRetentionPolicyAsync(request, ct);
        return NoContent();
    }
}
