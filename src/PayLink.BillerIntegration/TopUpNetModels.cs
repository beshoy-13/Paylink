namespace PayLink.BillerIntegration;

internal sealed record TopUpNetPaymentBody(string PaymentReference, string Subscriber, decimal Amount);

internal sealed record TopUpNetReply(string? PaymentReference, string? Status, string? TopUpId, string? Reason);