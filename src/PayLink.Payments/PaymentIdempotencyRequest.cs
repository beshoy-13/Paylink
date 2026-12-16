using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// Canonical client-controlled payment request data used for idempotency.
/// Calculated values (fee/total) are intentionally excluded so a replay with
/// the same original request still maps to the same payment even if pricing
/// rules change later. Biller-specific fields are included because they change
/// the biller request meaning.
/// </summary>
public sealed record PaymentIdempotencyRequest(
    Guid AccountId,
    string Key,
    Guid? AgentAccountId,
    Guid BillerServiceId,
    Money Amount,
    Money FeeAmount,
    Money TotalAmount,
    IReadOnlyDictionary<string, string>? Fields = null);