using System.ComponentModel.DataAnnotations;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

using PayLink.Accounts;
using PayLink.Api.Authentication;
using PayLink.Api.Common;

using static PayLink.Api.Authentication.AuthenticationRegistration;

namespace PayLink.Api.Controllers.Auth;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(IAccountService accounts, ITokenService tokens) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginPolicy)]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var result = await accounts.AuthenticateAsync(
            new LoginCommand(request.Email, request.Password), ct);

        if (!result.IsSuccess)
            return result.ToProblem(this);

        var accessToken = tokens.Issue(result.Value);
        return Ok(new LoginResponse(accessToken.Value, accessToken.TokenType, accessToken.ExpiresAtUtc));
    }
}

public sealed class LoginRequest
{
    [Required]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;
}

public sealed record LoginResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAtUtc);