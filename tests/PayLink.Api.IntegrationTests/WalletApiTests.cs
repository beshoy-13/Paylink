using System.Net;

namespace PayLink.Api.IntegrationTests;

public sealed class WalletApiTests
{
    private const string AccountId = "a0000000-0000-0000-0000-000000000001";
    private static readonly string WalletUrl = $"/api/v1/accounts/{AccountId}/wallet";

    [Theory]
    [InlineData("")]
    [InlineData("/transactions")]
    public async Task WalletReads_WithoutAuthentication_ReturnUnauthorized(string suffix)
    {
        using var response = await ApiRequests.SendAsync(
            role: null, HttpMethod.Get, WalletUrl + suffix);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TopUpCard_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var response = await ApiRequests.SendAsync(
            role: null, HttpMethod.Post, WalletUrl + "/top-ups/card",
            new { amount = 100m, cardToken = "tok_test_visa" }, idempotencyKey: "key-1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TopUpCard_MissingIdempotencyKey_ReturnsBadRequest()
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, WalletUrl + "/top-ups/card",
            new { amount = 100m, cardToken = "tok_test_visa" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public async Task TopUpCard_InvalidAmount_ReturnsBadRequest(decimal amount)
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, WalletUrl + "/top-ups/card",
            new { amount, cardToken = "tok_test_visa" }, idempotencyKey: "key-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TopUpCard_MissingCardToken_ReturnsBadRequest()
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, WalletUrl + "/top-ups/card",
            new { amount = 100m, cardToken = "" }, idempotencyKey: "key-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TopUpAgentCash_MissingIdempotencyKey_ReturnsBadRequest()
    {
        using var response = await ApiRequests.SendAsync(
            "Agent", HttpMethod.Post, WalletUrl + "/top-ups/agent-cash",
            new { amount = 300m, agentId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}