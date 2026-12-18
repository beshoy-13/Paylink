using System.Net;

namespace PayLink.Api.IntegrationTests;

public sealed class FraudStatusApiTests
{
    private const string Url = "/api/v1/accounts/a0000000-0000-0000-0000-000000000001/fraud-status";

    [Fact]
    public async Task FraudStatus_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var response = await ApiRequests.SendAsync(role: null, HttpMethod.Get, Url);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task FraudStatus_CustomerRole_ReturnsForbidden()
    {
        using var response = await ApiRequests.SendAsync("Customer", HttpMethod.Get, Url);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}