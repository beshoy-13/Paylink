using System.Net;
using System.Text;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class ElectroCoAdapterTests
{
    private static readonly BillerPaymentRequest Request = new(
        "PAY-1",
        "ELECTRICITY",
        Money.Of(350m),
        new Dictionary<string, string> { ["meterNumber"] = "12345" });

    [Fact]
    public async Task PayAsync_BillerSucceeds_ReturnsSucceededWithReference()
    {
        ElectroCoAdapter adapter = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"succeeded","billerReference":"EC-1","reason":null}"""));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Succeeded, result.Status);
        Assert.Equal("EC-1", result.BillerReference);
    }

    [Fact]
    public async Task PayAsync_BillerRefuses_ReturnsRefusedWithReason()
    {
        ElectroCoAdapter adapter = CreateAdapter(() => Json(
            """{"paymentReference":"PAY-1","status":"refused","billerReference":null,"reason":"Meter not found"}"""));

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("Meter not found", result.Reason);
    }

    [Fact]
    public async Task PayAsync_BillerTimesOut_ReturnsUnknown()
    {
        ElectroCoAdapter adapter = CreateAdapter(() => throw new TaskCanceledException());

        BillerPaymentResult result = await adapter.PayAsync(Request);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    private static ElectroCoAdapter CreateAdapter(Func<HttpResponseMessage> respond)
    {
        HttpClient client = new(new FakeHandler(respond)) { BaseAddress = new Uri("http://electroco") };

        return new ElectroCoAdapter(client);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }
}