using System.Net;
using System.Net.Http.Headers;

namespace PayLink.Api.IntegrationTests;

public sealed class AuthenticationBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FeeQuote_WithoutAuthentication_ReturnsUnauthorized(bool includeAuthorizationHeader)
    {
        using var factory = ApiTestHost.CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/v1/fees/quote?billerServiceId=f0000000-0000-0000-0000-000000000001&amount=1.00");

        if (includeAuthorizationHeader)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-valid-token");
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_RemainsAnonymous()
    {
        using var factory = ApiTestHost.CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
