using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace PayLink.Api.IntegrationTests;

public sealed class ReconciliationApiTests
{
    [Fact]
    public async Task Upload_SupportUser_ReturnsUnavailableWithoutProcessing()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Support");
        using var client = factory.CreateClient();
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent("b0000000-0000-0000-0000-000000000001"), "billerId");
        content.Add(new StringContent("2026-03-20"), "settlementDate");
        content.Add(
            new ByteArrayContent("reference,amount,status,date"u8.ToArray()),
            "file",
            "settlement.csv");

        using var response = await client.PostAsync("/api/v1/reconciliation/upload", content);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.Status);
        Assert.Contains("No file was processed or payment state changed", problem.Detail);
    }

    [Fact]
    public async Task ReconciliationRun_CustomerRole_ReturnsForbidden()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reconciliation/4b1f457b-c44a-4a2d-bb38-84bf272c58f8");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReconciliationRun_AdminRole_ReturnsUnavailableUntilStorageIsAvailable()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Admin");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reconciliation/4b1f457b-c44a-4a2d-bb38-84bf272c58f8");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ReconciliationItems_SupportRole_ReturnsUnavailableUntilStorageIsAvailable()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Support");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reconciliation/4b1f457b-c44a-4a2d-bb38-84bf272c58f8/items?page=2&pageSize=10");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
