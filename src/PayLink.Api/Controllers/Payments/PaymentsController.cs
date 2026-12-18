using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Api.Controllers;

public sealed record InitiatePaymentRequest(
    Guid BillerServiceId,
    decimal Amount,
    string? IdempotencyKey,
    Guid? AgentAccountId = null,
    IReadOnlyDictionary<string, string>? Fields = null);

public sealed record PaymentStatusResponse(
    Guid PaymentId,
    string Status,
    Guid BillerServiceId,
    Guid? AgentAccountId,
    decimal Amount,
    decimal FeeAmount,
    decimal TotalAmount,
    string? BillerReference,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt)
{
    public static PaymentStatusResponse From(Payment payment) =>
        new(
            payment.Id,
            payment.Status.ToString(),
            payment.BillerServiceId,
            payment.AgentAccountId,
            payment.Amount.Amount,
            payment.FeeAmount.Amount,
            payment.TotalAmount.Amount,
            payment.BillerReference,
            payment.FailureReason,
            payment.CreatedAt,
            payment.CompletedAt);
}

[Authorize]
[Route("api/v1/payments")]
public sealed class PaymentsController(
    PaymentOrchestrator orchestrator,
    IPaymentQuery paymentQuery) : ApiControllerBase
{
    [HttpPost]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> InitiatePayment(
        [FromBody] InitiatePaymentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKeyHeader,
        CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out Guid accountId))
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthenticated",
                Detail = "The authenticated account identity is missing or not valid."
            });
        }

        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid amount",
                Detail = "Amount must be positive with at most 2 decimal places."
            });
        }

        string? idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? idempotencyKeyHeader
            : request.IdempotencyKey;

        var command = new PaymentCommand(
            accountId,
            idempotencyKey ?? string.Empty,
            request.BillerServiceId,
            Money.Of(request.Amount),
            request.AgentAccountId,
            request.Fields);

        PaymentOutcome outcome = await orchestrator.PayAsync(command, cancellationToken);

        if (outcome.Kind == PaymentOutcomeKind.InvalidRequest)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid payment request",
                Detail = outcome.Reason ?? "The payment request is not valid."
            });
        }

        if (outcome.PaymentId is null)
        {
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Payment outcome missing",
                detail: "The payment flow did not return a payment identifier.");
        }

        Payment? payment = await paymentQuery.FindByIdAsync(outcome.PaymentId.Value, cancellationToken);
        if (payment is null)
        {
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Payment not found after processing",
                detail: "The payment was processed but could not be read back.");
        }

        PaymentStatusResponse response = PaymentStatusResponse.From(payment);

        if (outcome.Kind == PaymentOutcomeKind.InProgress)
        {
            return AcceptedAtAction(nameof(GetPayment), new { paymentId = payment.Id }, response);
        }

        return CreatedAtAction(nameof(GetPayment), new { paymentId = payment.Id }, response);
    }

    [HttpGet("{paymentId:guid}")]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPayment(Guid paymentId, CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out Guid accountId))
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthenticated",
                Detail = "The authenticated account identity is missing or not valid."
            });
        }

        Payment? payment = await paymentQuery.FindByIdAsync(paymentId, cancellationToken);
        if (payment is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Payment not found",
                Detail = "No payment exists with the supplied identifier."
            });
        }

        if (payment.AccountId != accountId)
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "You are not authorized to access this payment.");
        }

        return Ok(PaymentStatusResponse.From(payment));
    }

    private bool TryGetAccountId(out Guid accountId)
    {
        string? value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out accountId);
    }
}