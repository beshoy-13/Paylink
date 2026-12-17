using PayLink.SharedKernel;

namespace PayLink.BillerIntegration;

public interface IBillerAdapter
{
    string BillerCode { get; }

    Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default);

    Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default);

    Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default);
}

public sealed record BillInquiryRequest(string ServiceCode, IReadOnlyDictionary<string, string> Fields);

public sealed record BillInquiryResult(bool Found, Money Amount, string? Reason);

public sealed record BillerPaymentRequest(
    string PaymentReference,
    string ServiceCode,
    Money Amount,
    IReadOnlyDictionary<string, string> Fields);

public enum BillerPaymentStatus
{
    Succeeded,
    Refused,
    Accepted,
    Unknown,
    NotFound
}

public sealed record BillerPaymentResult(BillerPaymentStatus Status, string? BillerReference, string? Reason);