using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using PayLink.Payments;

namespace PayLink.Api.IntegrationTests;

public class IdempotencyConflictMappingTests
{
    [Fact]
    public async Task IdempotencyConflict_Returns409ProblemDetails()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // This test does not provision a database; the endpoint is in-memory.
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.ConfigureTestServices(services =>
                services.AddLogging(logging => logging.ClearProviders()));
            builder.Configure(app =>
            {
                app.UseExceptionHandler();
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapGet("/__test/conflict", context =>
                        throw new IdempotencyConflictException(Guid.Parse("c9188493-1a66-4f34-8838-57bb3d94b442"), "request-123"));
                });
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync("/__test/conflict");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(409, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Idempotency conflict", doc.RootElement.GetProperty("title").GetString());
        Assert.Contains("request-123", doc.RootElement.GetProperty("detail").GetString());
    }
}