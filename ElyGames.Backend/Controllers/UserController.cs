using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Responses.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ElyGames.Backend.Controllers;

[ApiController]
[Authorize]
[Route("ElyGames/[controller]")]
public sealed class UserController : ControllerBase
{
    private readonly IUserService _users;


    public UserController(IUserService users)
    {
        _users = users;
    }




    [HttpGet("GetPrivateUserInfo")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<UserPrivateInfoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserPrivateInfoResponse>> GetPrivateUserInfo(CancellationToken cancellationToken)
    {
        if (AccessSessionContext.Read(User) is not { } caller)
        {
            return Unauthorized();
        }

        var profile = await _users.GetPrivateUserInfoAsync(caller.UserId, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }
}
