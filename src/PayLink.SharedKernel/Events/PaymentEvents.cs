namespace PayLink.SharedKernel.Events;

// Module-local event shapes consumed by PaymentNotificationHandler.
// MassTransit messages are defined separately in PaymentIntegrationEvents.cs.

// The payment became Unknown (biller timeout): the customer is told it is being processed.
public sealed record PaymentProcessing(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    Money Amount,
    DateTimeOffset OccurredAt);

// The payment reached Completed. Total = bill amount + fee.
public sealed record PaymentCompleted(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    Money Amount,
    Money Fee,
    Money Total,
    DateTimeOffset OccurredAt);

// The payment failed and the hold was released (Failed -> Refunded).
public sealed record PaymentRefunded(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    Money RefundedAmount,
    string Reason,
    DateTimeOffset OccurredAt);

// The payment failed but its hold could not yet be released.
public sealed record PaymentFailed(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    Money Amount,
    string Reason,
    DateTimeOffset OccurredAt);