using System.Net;
using System.Text;
using System.Text.Json;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class TopUpNetAdapterTests
{
    private const string NotFoundBody = """{"paymentReference":"PAY-1","status":"not_found","topUpId":null,"reason":"Top-up not found"}""";

    private static readonly BillerPaymentRequest MobileRequest = new(
        "PAY-1",
        "MOBILE_TOPUP",
        Money.Of(100m),
        new Dictionary<string, string> { ["phoneNumber"] = "01012345678" });

    private static readonly BillerPaymentRequest InternetRequest = new(
        "PAY-2",
        "INTERNET",
        Money.Of(200m),
        new Dictionary<string, string> { ["landlineNumber"] = "0225551234" });

    [Fact]
    public async Task PayAsync_SendsPostToTopUpsWithReferenceSubscriberAndAmount()
    {
        (TopUpNetAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(AcceptedBody));

        await adapter.PayAsync(MobileRequest);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/topups", handler.Path);
        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("PAY-1", body.RootElement.GetProperty("paymentReference").GetString());
        Assert.Equal("01012345678", body.RootElement.GetProperty("subscriber").GetString());
        Assert.Equal(100m, body.RootElement.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task PayAsync_InternetService_UsesLandlineNumberAsSubscriber()
    {
        (TopUpNetAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(AcceptedBody));

        await adapter.PayAsync(InternetRequest);

        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("0225551234", body.RootElement.GetProperty("subscriber").GetString());
    }

    [Fact]
    public async Task PayAsync_BillerAccepts_ReturnsAcceptedWithTopUpId()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(AcceptedBody));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Accepted, result.Status);
        Assert.Equal("TU-1", result.BillerReference);
    }

    [Fact]
    public async Task PayAsync_BillerRefuses_ReturnsRefusedWithReason()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"refused","topUpId":null,"reason":"Subscriber not found"}"""));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("Subscriber not found", result.Reason);
    }

    [Fact]
    public async Task PayAsync_BillerTimesOut_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => throw new TaskCanceledException());

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_ServerError_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_NullBody_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json("null"));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_UnrecognisedStatus_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json("""{"paymentReference":"PAY-1","status":"maybe"}"""));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_NotFoundResponse_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(NotFoundBody, HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.PayAsync(MobileRequest);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_SendsGetToTopUpReference()
    {
        (TopUpNetAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(StatusBody("success")));

        await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("/topups/PAY-1", handler.Path);
    }

    [Fact]
    public async Task GetStatusAsync_Success_ReturnsSucceeded()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(StatusBody("success")));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
        Assert.Equal("TU-1", result.BillerReference);
    }

    [Fact]
    public async Task GetStatusAsync_Failed_ReturnsRefusedWithReason()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"failed","topUpId":"TU-1","reason":"Operator rejected"}"""));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("Operator rejected", result.Reason);
    }

    [Fact]
    public async Task GetStatusAsync_Pending_ReturnsAccepted()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(StatusBody("pending")));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Accepted, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_BillerSaysNoSuchTopUp_ReturnsUnknownSoTheHoldStays()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => Json(NotFoundBody, HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
        Assert.Equal("Payment not found at biller yet", result.Reason);
    }

    [Fact]
    public async Task GetStatusAsync_NotFoundWithoutBillerMessage_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_ServerError_ReturnsUnknown()
    {
        (TopUpNetAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task InquireAsync_TopUpHasNoBill_ReturnsNotFound()
    {
        (TopUpNetAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(AcceptedBody));

        BillInquiryResult result = await adapter.InquireAsync(new BillInquiryRequest(
            "MOBILE_TOPUP",
            new Dictionary<string, string> { ["phoneNumber"] = "01012345678" }));

        Assert.False(result.Found);
        Assert.Equal("Top-up services have no bill to look up", result.Reason);
        Assert.Null(handler.Method);
    }

    private const string AcceptedBody = """{"paymentReference":"PAY-1","status":"accepted","topUpId":"TU-1","reason":null}""";

    private static string StatusBody(string status) =>
        $$"""{"paymentReference":"PAY-1","status":"{{status}}","topUpId":"TU-1","reason":null}""";

    private static (TopUpNetAdapter Adapter, FakeHandler Handler) CreateAdapter(Func<HttpResponseMessage> respond)
    {
        FakeHandler handler = new(respond);
        HttpClient client = new(handler) { BaseAddress = new Uri("http://topupnet") };

        return (new TopUpNetAdapter(client), handler);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public string? Path { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            return respond();
        }
    }
}