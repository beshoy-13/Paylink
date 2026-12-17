using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Fees;
using PayLink.SharedKernel;

namespace PayLink.Api.Controllers;

public sealed record FeeQuoteResponse(decimal Amount, decimal Fee, decimal Total);

[Authorize]
[Route("api/v1/fees")]
public sealed class FeesController(IFeeCalculation fees) : ApiControllerBase
{
    [HttpGet("quote")]
    [ProducesResponseType<FeeQuoteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<FeeQuoteResponse> Quote(
        [FromQuery] Guid billerServiceId,
        [FromQuery] decimal amount)
    {
        if (amount <= 0m || decimal.Round(amount, 2) != amount)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid amount",
                Detail = "Amount must be positive with at most 2 decimal places."
            });
        }

        try
        {
            Money originalAmount = Money.Of(amount);
            Money fee = fees.CalculateFee(billerServiceId, originalAmount);
            return Ok(new FeeQuoteResponse(originalAmount.Amount, fee.Amount, (originalAmount + fee).Amount));
        }
        catch (FeeRuleNotFoundException exception)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Fee rule not found",
                Detail = exception.Message
            });
        }
    }
}