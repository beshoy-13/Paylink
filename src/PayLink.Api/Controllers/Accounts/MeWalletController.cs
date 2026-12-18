using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Accounts;
using PayLink.Api.Common;
using PayLink.SharedKernel;

namespace PayLink.Api.Controllers.Accounts;

[ApiController]
[Authorize]
[Route("api/v1/me/wallet")]
public class MeWalletController : ControllerBase
{
    private readonly IWalletService _wallet;
    private readonly ICurrentActor _actor;

    public MeWalletController(IWalletService wallet, ICurrentActor actor)
        => (_wallet, _actor) = (wallet, actor);

    /// <summary>Available and held balance of the logged-in account.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(BalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBalances(CancellationToken ct)
    {
        if (_actor.ActorAccountId is not Guid accountId)
            return Unauthorized();

        var result = await _wallet.GetBalancesAsync(accountId, ct);
        return result.IsSuccess
            ? Ok(new BalanceResponse(result.Value.AvailableBalance.Amount, result.Value.HeldBalance.Amount))
            : result.ToProblem(this);
    }

    /// <summary>Ledger history of the logged-in account, paged.</summary>
    [HttpGet("transactions")]
    [ProducesResponseType(typeof(IEnumerable<LedgerEntryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransactions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (_actor.ActorAccountId is not Guid accountId)
            return Unauthorized();

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var result = await _wallet.GetHistoryAsync(accountId, page, pageSize, ct);
        return result.IsSuccess
            ? Ok(result.Value.Select(e => new LedgerEntryResponse(
                  e.Id, e.Type.ToString(), e.Amount.Amount, e.CreatedAtUtc, e.Description)))
            : result.ToProblem(this);
    }
}
