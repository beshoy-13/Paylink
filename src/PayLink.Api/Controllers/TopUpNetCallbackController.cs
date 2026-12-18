using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.BillerIntegration;

namespace PayLink.Api.Controllers;

[AllowAnonymous]
[Route("api/v1/callbacks/topupnet")]
public sealed class TopUpNetCallbackController(
    BillerCallbackService callbacks,
    TopUpNetCallbackSettings settings) : ApiControllerBase
{
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Receive([FromBody] TopUpNetCallbackBody body, CancellationToken cancellationToken)
    {
        BillerPaymentStatus? status = body.Status switch
        {
            "success" => BillerPaymentStatus.Succeeded,
            "failed" => BillerPaymentStatus.Refused,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(body.EventId) || string.IsNullOrWhiteSpace(body.PaymentReference) || status is null)
        {
            return BadRequest();
        }

        BillerCallbackResult result = await callbacks.ProcessAsync(
            settings.IntegrationId,
            new BillerCallback("TOPUPNET", body.EventId, body.PaymentReference, body.TopUpId, status.Value, body.Reason),
            cancellationToken);

        return Ok(new { result = result.ToString() });
    }
}

public sealed record TopUpNetCallbackBody(
    string? EventId,
    string? PaymentReference,
    string? Status,
    string? TopUpId,
    string? Reason);