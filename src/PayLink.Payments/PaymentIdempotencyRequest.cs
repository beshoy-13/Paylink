using PayLink.SharedKernel;

namespace PayLink.Payments;

public sealed record PaymentIdempotencyRequest(
    Guid AccountId,
    string Key,
    Guid? AgentAccountId,
    Guid BillerServiceId,
    Money Amount,
    Money FeeAmount,
    Money TotalAmount);