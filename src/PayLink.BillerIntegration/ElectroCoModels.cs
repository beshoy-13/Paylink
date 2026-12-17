namespace PayLink.BillerIntegration;

internal sealed record ElectroCoBill(string? MeterNumber, decimal? Amount);

internal sealed record ElectroCoPaymentBody(string PaymentReference, string MeterNumber, decimal Amount);

internal sealed record ElectroCoPaymentReply(string? PaymentReference, string? Status, string? BillerReference, string? Reason);