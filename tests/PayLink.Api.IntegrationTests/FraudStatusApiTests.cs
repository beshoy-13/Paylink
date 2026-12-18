using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class FraudStatusApiTests : IAsyncLifetime
{
    private const string Url = "/api/v1/accounts/a0000000-0000-0000-0000-000000000001/fraud-status";
    [Obsolete]
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder().WithImage("postgres:16").Build();
    private WebApplicationFactory<Program> _factory = default!;
    private HttpClient _client = default!;

    [Obsolete]
    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        _factory = ApiTestHost.CreateFactory(authenticate: true, role: "Admin", configureServices: services =>
        {
            foreach (var descriptor in services.Where(s =>
                s.ServiceType == typeof(DbContextOptions<PayLinkDbContext>)
                || s.ServiceType == typeof(IDbContextFactory<PayLinkDbContext>)
                || s.ServiceType.Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal)).ToList())
            {
                services.Remove(descriptor);
            }

            services.AddDbContextFactory<PayLinkDbContext>(options => options.UseNpgsql(_db.GetConnectionString()));
        });
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<PayLinkDbContext>().Database.MigrateAsync();
        _client = _factory.CreateClient();
    }

    [Obsolete]
    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    private static object NewAccount() => new
    {
        fullName = "Test User",
        email = $"{Guid.NewGuid():N}@example.com",
        phoneNumber = $"+2010{Random.Shared.Next(10000000, 99999999)}",
        password = "Passw0rd!",
        role = "Customer"
    };

    private async Task<Guid> RegisterAccountAsync()
    {
        var res = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount());
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetGuid();
    }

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

    [Fact]
    public async Task FraudStatus_UnknownAccount_ReturnsNotFound()
    {
        var url = $"/api/v1/accounts/{Guid.NewGuid()}/fraud-status";
        using var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task FraudStatus_ExistingAccount_ReturnsStatus()
    {
        Guid id = await RegisterAccountAsync();
        using var response = await _client.GetAsync(
            $"/api/v1/accounts/{id}/fraud-status");

        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body}");

        // Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("accountBlocked").GetBoolean());
        Assert.Equal(5000m, doc.RootElement.GetProperty("dailyLimit").GetDecimal());   // Basic limit
    }
}