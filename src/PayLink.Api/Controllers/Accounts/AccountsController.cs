using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Accounts;
using PayLink.Api.Common;

namespace PayLink.Api.Controllers.Accounts;

[ApiController]
[Authorize]
[Route("api/v1/accounts")]
public class AccountsController : ControllerBase
{
    private readonly IAccountService _accounts;
    public AccountsController(IAccountService accounts) => _accounts = accounts;

    /// <summary>Self-register a Customer or Agent. Starts at Basic verification.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterAccountRequest request, CancellationToken ct)
    {
        var command = new RegisterAccountCommand(
            request.FullName, request.Email, request.PhoneNumber, request.Password,
            Enum.Parse<AccountRole>(request.Role));

        var result = await _accounts.RegisterAsync(command, ct);
        if (!result.IsSuccess) return result.ToProblem(this);

        var dto = AccountResponse.From(result.Value);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    /// <summary>Get one account.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var result = await _accounts.GetAsync(id, ct);
        return result.IsSuccess ? Ok(AccountResponse.From(result.Value)) : result.ToProblem(this);
    }

    /// <summary>Upgrade to Verified (raises the daily limit).</summary>
    [HttpPost("{id:guid}/verification")]
    [Authorize(Roles = "Admin,Support")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Verify(Guid id, CancellationToken ct)
    {
        var result = await _accounts.UpgradeToVerifiedAsync(id, ct);
        return result.IsSuccess ? Ok(AccountResponse.From(result.Value)) : result.ToProblem(this);
    }

    /// <summary>Block an account. A blocked account cannot do anything.</summary>
    [HttpPost("{id:guid}/block")]
    [Authorize(Roles = "Admin,Support")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Block(Guid id, BlockAccountRequest request, CancellationToken ct)
    {
        var result = await _accounts.BlockAsync(id, request.Reason, ct);
        return result.IsSuccess ? NoContent() : result.ToProblem(this);
    }

    /// <summary>Unblock an account.</summary>
    [HttpPost("{id:guid}/unblock")]
    [Authorize(Roles = "Admin,Support")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unblock(Guid id, CancellationToken ct)
    {
        var result = await _accounts.UnblockAsync(id, ct);
        return result.IsSuccess ? NoContent() : result.ToProblem(this);
    }
}