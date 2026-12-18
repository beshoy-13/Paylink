namespace PayLink.BillerIntegration;

internal sealed record ElectroCoBill(string? CustomerNumber, decimal? AmountDue);

internal sealed record ElectroCoPaymentBody(string Reference, string CustomerNumber, decimal Amount);

internal sealed record ElectroCoPaymentReply(string? Reference, string? Result, string? TransactionId, string? Message);