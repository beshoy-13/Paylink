using System.Net;
using System.Text;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class AquaCoAdapterTests
{
    private const string Envelope = """<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>{0}</soap:Body></soap:Envelope>""";

    private static readonly BillerPaymentRequest Request = new(
        "PAY-1",
        "WATER",
        Money.Of(100m),
        new Dictionary<string, string> { ["customerNumber"] = "20001" });

    private static readonly BillInquiryRequest Inquiry = new(
        "WATER",
        new Dictionary<string, string> { ["customerNumber"] = "20001" });

    [Fact]
    public async Task PayAsync_SendsSoapPostWithReferenceCustomerAndAmount()
    {
        (AquaCoAdapter adapter, FakeHandler handler) = CreateAdapter(() => Xml(PaidBody));

        await adapter.PayAsync(Request);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/aquaco", handler.Path);
        Assert.Equal("text/xml", handler.ContentType);
        Assert.Contains("<PayBillRequest>", handler.Body!);
        Assert.Contains("<PaymentReference>PAY-1</PaymentReference>", handler.Body!);
        Assert.Contains("<CustomerNumber>20001</CustomerNumber>", handler.Body!);
        Assert.Contains("<Amount>100.00</Amount>", handler.Body!);
    }

    [Fact]
    public async Task PayAsync_BillerAccepts_ReturnsSucceededWithTransactionId()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => Xml(PaidBody));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
        Assert.Equal("AQ-1", result.BillerReference);
    }

    [Fact]
    public async Task PayAsync_Overpayment_ReturnsRefusedWithErrorCode()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => Xml(
            "<PayBillResponse><Status>REFUSED</Status><ErrorCode>AQ-102</ErrorCode><Message>Amount exceeds the bill</Message></PayBillResponse>"));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("AQ-102: Amount exceeds the bill", result.Reason);
    }

    [Fact]
    public async Task PayAsync_BillerTimesOut_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => throw new TaskCanceledException());

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_ServerError_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_MalformedXml_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<not-closed", Encoding.UTF8, "text/xml")
        });

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_UnrecognisedStatus_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => Xml("<PayBillResponse><Status>MAYBE</Status></PayBillResponse>"));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_SendsSoapPostWithReference()
    {
        (AquaCoAdapter adapter, FakeHandler handler) = CreateAdapter(
            () => Xml(StatusBody("OK")));

        await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/aquaco", handler.Path);
        Assert.Contains("<GetPaymentStatusRequest>", handler.Body!);
        Assert.Contains("<PaymentReference>PAY-1</PaymentReference>", handler.Body!);
    }

    [Fact]
    public async Task GetStatusAsync_BillerConfirms_ReturnsSucceeded()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => Xml(StatusBody("OK")));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_BillerSaysNoSuchPayment_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => Xml(StatusBody("NOT_FOUND")));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_ServerError_ReturnsUnknown()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task InquireAsync_BillExists_ReturnsAmount()
    {
        (AquaCoAdapter adapter, FakeHandler handler) = CreateAdapter(() => Xml(
            "<GetBillResponse><Status>OK</Status><Amount>100.00</Amount></GetBillResponse>"));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.Contains("<GetBillRequest>", handler.Body!);
        Assert.Contains("<CustomerNumber>20001</CustomerNumber>", handler.Body!);
        Assert.True(result.Found);
        Assert.Equal(Money.Of(100m), result.Amount);
    }

    [Fact]
    public async Task InquireAsync_CustomerUnknown_ReturnsNotFound()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => Xml("<GetBillResponse><Status>NOT_FOUND</Status></GetBillResponse>"));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Bill not found", result.Reason);
    }

    [Fact]
    public async Task InquireAsync_MissingAmount_ReturnsNotFound()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(
            () => Xml("<GetBillResponse><Status>OK</Status></GetBillResponse>"));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Biller returned no amount", result.Reason);
    }

    [Fact]
    public async Task InquireAsync_BillerDown_ReturnsUnreachable()
    {
        (AquaCoAdapter adapter, _) = CreateAdapter(() => throw new HttpRequestException());

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Biller unreachable", result.Reason);
    }

    private const string PaidBody = "<PayBillResponse><Status>OK</Status><TransactionId>AQ-1</TransactionId></PayBillResponse>";

    private static string StatusBody(string status) =>
        $"<GetPaymentStatusResponse><Status>{status}</Status><TransactionId>AQ-1</TransactionId></GetPaymentStatusResponse>";

    private static (AquaCoAdapter Adapter, FakeHandler Handler) CreateAdapter(
        Func<HttpResponseMessage> respond)
    {
        FakeHandler handler = new(respond);
        HttpClient client = new(handler) { BaseAddress = new Uri("http://aquaco") };

        return (new AquaCoAdapter(client), handler);
    }

    private static HttpResponseMessage Xml(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                string.Format(Envelope, body),
                Encoding.UTF8,
                "text/xml")
        };

    private sealed class FakeHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public string? Path { get; private set; }

        public string? ContentType { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            ContentType = request.Content?.Headers.ContentType?.MediaType;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return respond();
        }
    }
}