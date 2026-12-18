using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using PayLink.Fees;

namespace PayLink.Api.IntegrationTests;

public sealed class AuthenticationBoundaryTests
{
    [Fact]
    public async Task FeeUpdate_NonAdmin_ReturnsForbidden()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer");
        using var client = factory.CreateClient();
        using var content = new StringContent("{\"fee\":3.00}", Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            "/api/v1/admin/fees/f0000000-0000-0000-0000-000000000001")
        {
            Content = content
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task FeeUpdate_NegativeFee_ReturnsBadRequest()
    {
        using var factory = ApiTestHost.CreateFactory(
            authenticate: true,
            role: "Admin",
            configureServices: services =>
            {
                services.RemoveAll<IFeeConfigurationStore>();
                services.AddSingleton<IFeeConfigurationStore, RejectingFeeConfigurationStore>();
            });
        using var client = factory.CreateClient();
        using var content = new StringContent("{\"fee\":-1.00}", Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            "/api/v1/admin/fees/f0000000-0000-0000-0000-000000000001")
        {
            Content = content
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconciliationUpload_WithoutAuthentication_ReturnsUnauthorized(
        bool includeAuthorizationHeader)
    {
        using var factory = ApiTestHost.CreateFactory();
        using var client = factory.CreateClient();
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent("b0000000-0000-0000-0000-000000000001"), "billerId");
        content.Add(new StringContent("2026-03-20"), "settlementDate");
        content.Add(
            new ByteArrayContent(Encoding.UTF8.GetBytes("reference,amount,status,date")),
            "file",
            "settlement.csv");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/reconciliation/upload")
        {
            Content = content
        };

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

    private sealed class RejectingFeeConfigurationStore : IFeeConfigurationStore
    {
        public Task<FeeConfigurationUpdateResult> UpdateFixedFeeAsync(
            Guid billerServiceId,
            decimal fee,
            Guid? actorAccountId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FeeConfigurationUpdateResult(
                false,
                null,
                null,
                "Fee must not be negative."));
    }
}