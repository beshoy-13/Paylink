using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// One request to pay a bill. The fee and total are computed by the flow from
/// the bill amount and the fee contract, so callers cannot supply amounts that
/// disagree with the configured fee rules.
/// </summary>
public sealed record PaymentCommand(
    Guid AccountId,
    string IdempotencyKey,
    Guid BillerServiceId,
    Money Amount,
    Guid? AgentAccountId = null,
    IReadOnlyDictionary<string, string>? Fields = null);