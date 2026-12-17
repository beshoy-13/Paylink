namespace PayLink.SharedKernel.Events;

// Transport contracts use primitive values so they remain independent of domain value-object serialization.
public sealed record PaymentProcessingIntegrationEvent(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    decimal Amount,
    DateTimeOffset OccurredAt);

public sealed record PaymentCompletedIntegrationEvent(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    decimal Amount,
    decimal Fee,
    decimal Total,
    DateTimeOffset OccurredAt);

public sealed record PaymentRefundedIntegrationEvent(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    decimal RefundedAmount,
    string Reason,
    DateTimeOffset OccurredAt);

public sealed record PaymentFailedIntegrationEvent(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    decimal Amount,
    string Reason,
    DateTimeOffset OccurredAt);