using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayLink.Accounts;
using PayLink.Api.Common;
using PayLink.SharedKernel;                                               

namespace PayLink.Api.Controllers.Accounts;

[ApiController]
[Authorize]
[Route("api/v1/accounts")]
public class AccountsController : ControllerBase
{
    private readonly IAccountService _accounts;
    private readonly ICurrentActor _actor;                                

    public AccountsController(IAccountService accounts, ICurrentActor actor)   
        => (_accounts, _actor) = (accounts, actor);

    private bool CanAccess(Guid accountId) =>                             
        User.IsInRole("Admin") || User.IsInRole("Support") ||
        _actor.ActorAccountId == accountId;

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

    /// <summary>Admin creates an agent account (agents are not self-service).</summary>
    [HttpPost("agents")]                                                  
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterAgent(RegisterAgentRequest request, CancellationToken ct)
    {
        var command = new RegisterAccountCommand(
            request.FullName, request.Email, request.PhoneNumber, request.Password, AccountRole.Agent);

        var result = await _accounts.RegisterAsync(command, ct);
        if (!result.IsSuccess) return result.ToProblem(this);

        var dto = AccountResponse.From(result.Value);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]                
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        if (!CanAccess(id))                                              
            return Problem(title: "account.forbidden",
                           detail: "You do not have access to this account.",
                           statusCode: StatusCodes.Status403Forbidden);

        var result = await _accounts.GetAsync(id, ct);
        return result.IsSuccess ? Ok(AccountResponse.From(result.Value)) : result.ToProblem(this);
    }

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