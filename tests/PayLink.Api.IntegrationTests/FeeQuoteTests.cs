using System.Net;
using System.Net.Http.Json;

using PayLink.Api.Controllers;

namespace PayLink.Api.IntegrationTests;

public sealed class FeeQuoteTests
{
    private const string ConfiguredServiceId = "f0000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task Quote_ValidAmount_ReturnsOriginalAmountFeeAndTotal()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer")
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:PayLink", string.Empty));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"/api/v1/fees/quote?billerServiceId={ConfiguredServiceId}&amount=100.00");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quote = await response.Content.ReadFromJsonAsync<FeeQuoteResponse>();
        Assert.NotNull(quote);
        Assert.Equal(100m, quote.Amount);
        Assert.Equal(2.5m, quote.Fee);
        Assert.Equal(102.5m, quote.Total);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.001")]
    public async Task Quote_InvalidAmount_ReturnsBadRequest(string amount)
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer")
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:PayLink", string.Empty));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"/api/v1/fees/quote?billerServiceId={ConfiguredServiceId}&amount={amount}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Quote_UnconfiguredService_ReturnsNotFound()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer")
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:PayLink", string.Empty));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/fees/quote?billerServiceId=00000000-0000-0000-0000-000000000000&amount=1.00");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}