namespace PayLink.BillerIntegration;

public sealed class TopUpNetAdapter(HttpClient httpClient) : IBillerAdapter
{
    public string BillerCode => "TOPUPNET";

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }

    public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }
}