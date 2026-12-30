using ElyGames.Backend.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;

namespace ElyGames.Backend.Tests.Infrastructure;

[ApiController]
[Route("LoggingProbe")]
public sealed class LoggingProbeController : ControllerBase
{
    [HttpGet("Throw")]
    public IActionResult Throw()
    {
        throw new InvalidOperationException("Private detail from the logging probe.");
    }


    [HttpGet("ServerError")]
    public IActionResult ServerError()
    {
        return StatusCode(StatusCodes.Status500InternalServerError);
    }


    [HttpGet("BadRequest")]
    public IActionResult InvalidInput()
    {
        return BadRequest();
    }


    [HttpGet("Banned")]
    public IActionResult Banned()
    {
        throw new BannedAccountException();
    }
}
