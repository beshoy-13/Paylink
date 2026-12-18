using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Accounts;
using PayLink.Api.Common;
using PayLink.SharedKernel;

namespace PayLink.Api.Controllers.Accounts;

[ApiController]
[Authorize(Roles = "Customer,Agent,Admin,Support")]
[Route("api/v1/accounts/{accountId:guid}/wallet")]
public class WalletController : ControllerBase
{
    private const string IdempotencyHeader = "Idempotency-Key";

    private readonly IWalletService _wallet;
    private readonly ITopUpService _topUps;

    public WalletController(IWalletService wallet, ITopUpService topUps)
        => (_wallet, _topUps) = (wallet, topUps);

    /// <summary>Available and held balance, computed from the ledger.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(WalletBalances), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBalances(Guid accountId, CancellationToken ct)
    {
        var result = await _wallet.GetBalancesAsync(accountId, ct);
        return result.IsSuccess
            ? Ok(new BalanceResponse(result.Value.AvailableBalance.Amount, result.Value.HeldBalance.Amount))
            : result.ToProblem(this);
    }

    /// <summary>Ledger history, paged.</summary>
    [HttpGet("transactions")]
    [ProducesResponseType(typeof(IEnumerable<LedgerEntryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransactions(
        Guid accountId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);   // never let a caller ask for a million rows

        var result = await _wallet.GetHistoryAsync(accountId, page, pageSize, ct);
        return result.IsSuccess
            ? Ok(result.Value.Select(e => new LedgerEntryResponse(
                  e.Id, e.Type.ToString(), e.Amount.Amount, e.CreatedAtUtc, e.Description)))
            : result.ToProblem(this);
    }

    /// <summary>Top up by simulated card. Requires an Idempotency-Key header.</summary>
    [HttpPost("top-ups/card")]
    [ProducesResponseType(typeof(TopUpResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(TopUpResponse), StatusCodes.Status200OK)]   // replay of the same key
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TopUpByCard(
        Guid accountId,
        [FromHeader(Name = IdempotencyHeader)] string? idempotencyKey,
        CardTopUpRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return MissingKey();

        var result = await _topUps.TopUpByCardAsync(
            accountId, Money.Of(request.Amount), request.CardToken, idempotencyKey, ct);

        return ToTopUpResponse(result);
    }

    /// <summary>Top up with cash handed to an agent. Requires an Idempotency-Key header.</summary>
    [HttpPost("top-ups/agent-cash")]
    [ProducesResponseType(typeof(TopUpResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(TopUpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TopUpByAgentCash(
        Guid accountId,
        [FromHeader(Name = IdempotencyHeader)] string? idempotencyKey,
        AgentCashTopUpRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return MissingKey();

        var result = await _topUps.TopUpByAgentCashAsync(
            accountId, request.AgentId, Money.Of(request.Amount), idempotencyKey, ct);

        return ToTopUpResponse(result);
    }

    private ObjectResult MissingKey() =>
        Problem(title: "request.missing_key",
                detail: $"The {IdempotencyHeader} header is required.",
                statusCode: StatusCodes.Status400BadRequest);

    private IActionResult ToTopUpResponse(Result<TopUpOutcome> result)
    {
        if (!result.IsSuccess) return result.ToProblem(this);

        var v = result.Value;
        var dto = new TopUpResponse(v.TopUpId, v.Amount.Amount, v.NewAvailable.Amount, v.IsReplay);
        return v.IsReplay ? Ok(dto) : StatusCode(StatusCodes.Status201Created, dto);
    }
}