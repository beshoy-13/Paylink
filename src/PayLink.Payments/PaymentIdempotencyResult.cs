namespace PayLink.Payments;

public sealed record PaymentIdempotencyResult(
    Payment Payment,
    PaymentIdempotencyStatus Status);