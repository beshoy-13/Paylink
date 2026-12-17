// using Microsoft.AspNetCore.Mvc;

// using PayLink.Fees;
// using PayLink.SharedKernel;

// namespace PayLink.Api.Controllers;

// public record FeeQuoteResponse(decimal Amount, decimal Fee, decimal Total, bool PromotionApplied);

// [ApiController]
// [Route("api/fees")]
// public class FeesController(IFeeCalculation fees) : ControllerBase
// {
//     private const decimal LargestAmount = 1_000_000_000m;

//     [HttpGet("quote")]
//     [ProducesResponseType<FeeQuoteResponse>(StatusCodes.Status200OK)]
//     [ProducesResponseType(StatusCodes.Status400BadRequest)]
//     [ProducesResponseType(StatusCodes.Status404NotFound)]
//     public async Task<ActionResult<FeeQuoteResponse>> Quote(
//         [FromQuery] Guid billerServiceId, [FromQuery] decimal amount, CancellationToken cancellationToken)
//     {
//         if (amount <= 0m || amount > LargestAmount || decimal.Round(amount, 2) != amount)
//         {
//             ModelState.AddModelError(nameof(amount), "Amount must be positive with at most 2 decimal places.");
//             return ValidationProblem(ModelState);
//         }

//         var quote = await fees.QuoteAsync(billerServiceId, Money.Of(amount), cancellationToken);
//         if (quote is null) return NotFound();

//         return new FeeQuoteResponse(quote.Amount.Amount, quote.Fee.Amount, quote.Total.Amount, quote.PromotionApplied);
//     }
// }