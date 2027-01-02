using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.Auth;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Responses.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ElyGames.Backend.Controllers;

[ApiController]
[Route("ElyGames/[controller]")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AuthController : ControllerBase
{
    private readonly IRequestValidationService _requestValidationService;
    private readonly IAuthService _authService;
    private readonly PasswordResetRequestQueue _passwordResetRequestQueue;
    private readonly IDeviceSessionService _sessions;
    private readonly IDeviceProofHttpHandlerService _deviceProofHttpHandlerService;


    public AuthController(
        IRequestValidationService requestValidationService,
        IAuthService authService,
        PasswordResetRequestQueue passwordResetRequestQueue, IDeviceSessionService sessions,
        IDeviceProofHttpHandlerService deviceProofHttpHandlerService)
    {
        _requestValidationService = requestValidationService;
        _authService = authService;
        _passwordResetRequestQueue = passwordResetRequestQueue;
        _sessions = sessions;
        _deviceProofHttpHandlerService = deviceProofHttpHandlerService;
    }




    [AllowAnonymous]
    [HttpPost("Register")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegistrationRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext);
        if (proof is null)
        {
            return failure!;
        }

        var response = await _authService.RegisterAsync(request, proof, ct);
        return response is null ? BadRequest() : WriteSession(response);
    }


    [AllowAnonymous]
    [HttpPost("Login")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext);
        if (proof is null)
        {
            return failure!;
        }

        var response = await _authService.LoginAsync(request, proof, ct);
        return response is null ? BadRequest() : WriteSession(response);
    }


    [Authorize(Roles = nameof(UserRole.UnverifiedUser))]
    [HttpPost("VerifyEmail")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyEmailAsync(EmailVerificationRequest request, CancellationToken ct)
    {
        if (AccessSessionContext.Read(User) is not { } session)
        {
            return Unauthorized();
        }

        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext, requireBearer: true);
        if (proof is null)
        {
            return failure!;
        }

        var response = await _authService.VerifyEmailAsync(session.UserId, session.SessionId, request.VerificationCode,
            proof, ct);
        return response is null ? BadRequest() : WriteSession(response);
    }


    [AllowAnonymous]
    [HttpPost("Refresh")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext);
        if (proof is null)
        {
            return failure!;
        }

        var response = await _sessions.RefreshAsync(RefreshTokenCookie.Read(Request), proof, ct);
        return response is null ? Unauthorized() : WriteSession(response);
    }


    [AllowAnonymous]
    [HttpPost("Logout")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var refresh = RefreshTokenCookie.Read(Request);
        if (Request.Headers.ContainsKey("Authorization"))
        {
            var authentication = await HttpContext.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || AccessSessionContext.Read(authentication.Principal) is not { } session)
            {
                return Unauthorized();
            }

            // Select the session from the bearer. A cookie may belong to a newer login in another tab.
            if (await _sessions.LogoutAsync(session.UserId, session.SessionId, refresh, ct))
            {
                RefreshTokenCookie.Clear(Response);
            }

            return NoContent();
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext);
        if (proof is null)
        {
            return failure!;
        }

        if (!await _sessions.LogoutWithRefreshAsync(refresh, proof, ct))
        {
            return Unauthorized();
        }

        RefreshTokenCookie.Clear(Response);
        return NoContent();
    }


    [Authorize]
    [HttpPost("LogoutBySessionIds")]
    [EnableRateLimiting(DeviceSessionConstants.RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> LogoutBySessionIds(SessionsLogoutRequest request, CancellationToken ct)
    {
        if (AccessSessionContext.Read(User) is not { } caller)
        {
            return Unauthorized();
        }

        if (!_requestValidationService.Validate(request))
        {
            return ValidationProblem(detail: $"Provide up to {DataLengthConstants.SessionIdsMaxCount} non-empty session IDs. Use an empty list to sign out everywhere.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var (proof, failure) = _deviceProofHttpHandlerService.Read(HttpContext, requireBearer: true);
        if (proof is null)
        {
            return failure!;
        }

        if (await _sessions.LogoutBySessionIdsAsync(caller.UserId, caller.SessionId, request.SessionIds,
            RefreshTokenCookie.Read(Request), proof, ct))
        {
            RefreshTokenCookie.Clear(Response);
        }

        return NoContent();
    }


    [AllowAnonymous]
    [HttpPost("SendPasswordResetEmail")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public IActionResult SendPasswordResetEmail(SendResetPasswordEmailRequest request)
    {
        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        _passwordResetRequestQueue.Enqueue(request.Email.Trim().ToLowerInvariant(),
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty);
        return Ok();
    }


    [AllowAnonymous]
    [HttpPost("ResetPassword")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        return await _authService.ResetPasswordAsync(request, ct) ? Ok() : BadRequest();
    }


    [Authorize]
    [HttpGet("ValidateToken")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public IActionResult ValidateToken()
    {
        return Ok();
    }


    private IActionResult WriteSession(IssuedAuthSession session)
    {
        RefreshTokenCookie.Set(Response, session);
        return Ok(session.Response);
    }
}
