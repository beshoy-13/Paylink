using System.Net;
using System.Text;
using System.Text.Json;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class ElectroCoAdapterTests
{
    private const string NotFoundBody = """{"paymentReference":"PAY-1","status":"not_found","billerReference":null,"reason":"Payment not found"}""";

    private static readonly BillerPaymentRequest Request = new(
        "PAY-1",
        "ELECTRICITY",
        Money.Of(350m),
        new Dictionary<string, string> { ["meterNumber"] = "12345" });

    private static readonly BillInquiryRequest Inquiry = new(
        "ELECTRICITY",
        new Dictionary<string, string> { ["meterNumber"] = "12345" });

    [Fact]
    public async Task PayAsync_SendsPostToPaymentsWithReferenceMeterAndAmount()
    {
        (ElectroCoAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(SucceededBody));

        await adapter.PayAsync(Request);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/payments", handler.Path);
        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("PAY-1", body.RootElement.GetProperty("paymentReference").GetString());
        Assert.Equal("12345", body.RootElement.GetProperty("meterNumber").GetString());
        Assert.Equal(350m, body.RootElement.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task PayAsync_BillerSucceeds_ReturnsSucceededWithReference()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(SucceededBody));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
        Assert.Equal("EC-1", result.BillerReference);
    }

    [Fact]
    public async Task PayAsync_BillerRefuses_ReturnsRefusedWithReason()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"refused","billerReference":null,"reason":"Meter not found"}"""));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("Meter not found", result.Reason);
    }

    [Fact]
    public async Task PayAsync_BillerTimesOut_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => throw new TaskCanceledException());

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_ServerError_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_NullBody_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json("null"));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task PayAsync_NotFoundResponse_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(NotFoundBody, HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_SendsGetToPaymentReference()
    {
        (ElectroCoAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json(SucceededBody));

        await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("/payments/PAY-1", handler.Path);
    }

    [Fact]
    public async Task GetStatusAsync_BillerConfirms_ReturnsSucceeded()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(SucceededBody));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_BillerRefuses_ReturnsRefused()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"refused","billerReference":null,"reason":"Biller refused"}"""));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("Biller refused", result.Reason);
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("processing")]
    [InlineData("pending")]
    public async Task GetStatusAsync_BillerStillProcessing_ReturnsAccepted(string status)
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(
            $$"""{"paymentReference":"PAY-1","status":"{{status}}","billerReference":null,"reason":"Still processing"}"""));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Accepted, result.Status);
    }

    [Theory]
    [InlineData("unexpected")]
    [InlineData("")]
    [InlineData(null)]
    public async Task GetStatusAsync_UnknownOrMissingStatus_ReturnsUnknown(string? status)
    {
        string body = status is null
            ? """{"paymentReference":"PAY-1","status":null,"billerReference":null,"reason":null}"""
            : $$"""{"paymentReference":"PAY-1","status":"{{status}}","billerReference":null,"reason":null}""";
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(body));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_MalformedJson_ReturnsUnknownNotRefused()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json("not-json"));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_Timeout_ReturnsUnknownNotRefused()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => throw new TaskCanceledException());

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_BillerSaysNoSuchPayment_ReturnsNotFound()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json(NotFoundBody, HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.NotFound, result.Status);
        Assert.Equal("Payment not found", result.Reason);
    }

    [Fact]
    public async Task GetStatusAsync_NotFoundWithoutBillerMessage_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.NotFound));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task GetStatusAsync_ServerError_ReturnsUnknown()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        BillerPaymentResult result = await adapter.GetStatusAsync("PAY-1");

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task InquireAsync_SendsGetToBillsWithMeterNumber()
    {
        (ElectroCoAdapter adapter, FakeHandler handler) = CreateAdapter(() => Json("""{"meterNumber":"12345","amount":350.00}"""));

        await adapter.InquireAsync(Inquiry);

        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("/bills/12345", handler.Path);
    }

    [Fact]
    public async Task InquireAsync_BillExists_ReturnsAmount()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json("""{"meterNumber":"12345","amount":350.00}"""));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.True(result.Found);
        Assert.Equal(Money.Of(350m), result.Amount);
    }

    [Fact]
    public async Task InquireAsync_MeterUnknown_ReturnsNotFound()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => new HttpResponseMessage(HttpStatusCode.NotFound));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Bill not found", result.Reason);
    }

    [Fact]
    public async Task InquireAsync_BillerDown_ReturnsUnreachable()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => throw new HttpRequestException());

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Biller unreachable", result.Reason);
    }

    [Fact]
    public async Task InquireAsync_MissingAmount_ReturnsNotFound()
    {
        (ElectroCoAdapter adapter, _) = CreateAdapter(() => Json("{}"));

        BillInquiryResult result = await adapter.InquireAsync(Inquiry);

        Assert.False(result.Found);
        Assert.Equal("Biller returned no amount", result.Reason);
    }

    private const string SucceededBody = """{"paymentReference":"PAY-1","status":"succeeded","billerReference":"EC-1","reason":null}""";

    private static (ElectroCoAdapter Adapter, FakeHandler Handler) CreateAdapter(Func<HttpResponseMessage> respond)
    {
        FakeHandler handler = new(respond);
        HttpClient client = new(handler) { BaseAddress = new Uri("http://electroco") };

        return (new ElectroCoAdapter(client), handler);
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