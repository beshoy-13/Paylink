using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// One request to pay a bill. The idempotency key belongs to the account, so
/// the same key from the same account returns the original result.
/// </summary>
public sealed record PaymentCommand(
    Guid AccountId,
    Guid? AgentAccountId,
    Guid BillerServiceId,
    Money Amount,
    Money FeeAmount,
    Money TotalAmount,
    string IdempotencyKey,
    IReadOnlyDictionary<string, string>? Fields = null);