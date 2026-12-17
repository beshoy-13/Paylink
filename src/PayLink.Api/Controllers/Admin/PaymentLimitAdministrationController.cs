using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Fraud;

namespace PayLink.Api.Controllers;

public sealed record PaymentLimitUpdateRequest(decimal Limit);

[Authorize(Roles = "Admin")]
[Route("api/v1/admin/limits")]
public sealed class PaymentLimitAdministrationController(
    IPaymentLimitConfigurationStore limitConfiguration) : ApiControllerBase
{
    [HttpPut("basic-daily")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateBasicDaily(
        [FromBody] PaymentLimitUpdateRequest request,
        CancellationToken cancellationToken)
    {
        PaymentLimitUpdateResult result =
            await limitConfiguration.UpdateBasicDailyLimitAsync(
                request.Limit,
                cancellationToken);
        return LimitResult(result);
    }

    [HttpPut("verified-daily")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateVerifiedDaily(
        [FromBody] PaymentLimitUpdateRequest request,
        CancellationToken cancellationToken)
    {
        PaymentLimitUpdateResult result =
            await limitConfiguration.UpdateVerifiedDailyLimitAsync(
                request.Limit,
                cancellationToken);
        return LimitResult(result);
    }

    [HttpPut("minimum-single")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateMinimumSingle(
        [FromBody] PaymentLimitUpdateRequest request,
        CancellationToken cancellationToken)
    {
        PaymentLimitUpdateResult result =
            await limitConfiguration.UpdateMinimumSinglePaymentAsync(
                request.Limit,
                cancellationToken);
        return LimitResult(result);
    }

    [HttpPut("maximum-single")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateMaximumSingle(
        [FromBody] PaymentLimitUpdateRequest request,
        CancellationToken cancellationToken)
    {
        PaymentLimitUpdateResult result =
            await limitConfiguration.UpdateMaximumSinglePaymentAsync(
                request.Limit,
                cancellationToken);
        return LimitResult(result);
    }

    private IActionResult LimitResult(PaymentLimitUpdateResult result) =>
        result.Succeeded
            ? NoContent()
            : BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid payment limit",
                Detail = result.Error
            });
}