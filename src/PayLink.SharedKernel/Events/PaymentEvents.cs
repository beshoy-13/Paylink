namespace PayLink.SharedKernel.Events;

// In-process events published by PayLink.Payments after the new state is saved
// (see docs/design/architecture-diagram.puml). Other modules subscribe to them
// instead of calling Payments' internal classes.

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