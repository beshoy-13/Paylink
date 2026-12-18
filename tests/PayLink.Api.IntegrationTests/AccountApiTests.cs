using System.Net;

namespace PayLink.Api.IntegrationTests;

public sealed class AccountsApiTests
{
    private const string AccountId = "a0000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task Register_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var response = await ApiRequests.SendAsync(
            role: null, HttpMethod.Post, "/api/v1/accounts",
            new { fullName = "Sara Ali", phone = "+201001234567", type = "Customer" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_MissingName_ReturnsBadRequest()
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, "/api/v1/accounts",
            new { fullName = "", phone = "+201001234567", type = "Customer" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("verification")]
    [InlineData("unblock")]
    public async Task AccountAdminActions_CustomerRole_ReturnForbidden(string action)
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, $"/api/v1/accounts/{AccountId}/{action}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Block_CustomerRole_ReturnsForbidden()
    {
        using var response = await ApiRequests.SendAsync(
            "Customer", HttpMethod.Post, $"/api/v1/accounts/{AccountId}/block",
            new { reason = "Suspicious activity" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Block_SupportWithoutReason_ReturnsBadRequest()
    {
        using var response = await ApiRequests.SendAsync(
            "Support", HttpMethod.Post, $"/api/v1/accounts/{AccountId}/block",
            new { reason = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetAccount_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var response = await ApiRequests.SendAsync(
            role: null, HttpMethod.Get, $"/api/v1/accounts/{AccountId}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}