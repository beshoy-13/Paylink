using System.Net;

namespace PayLink.Api.IntegrationTests;

public class HealthTests
{
    [Fact]
    public async Task Health_returns_ok()
    {
        using var factory = ApiTestHost.CreateFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}