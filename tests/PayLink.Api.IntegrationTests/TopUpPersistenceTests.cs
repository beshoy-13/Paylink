using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class TopUpPersistenceTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private WebApplicationFactory<Program> _factory = default!;
    private HttpClient _client = default!;
    private static readonly Guid TestActorId = Guid.Parse("b0000000-0000-0000-0000-000000000002");


    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        _factory = ApiTestHost.CreateFactory(authenticate: true, role: "Admin", configureServices: services =>
        {
            foreach (var d in services.Where(s => s.ServiceType == typeof(DbContextOptions<PayLinkDbContext>)
                || s.ServiceType == typeof(IDbContextFactory<PayLinkDbContext>)
                || s.ServiceType.Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal)).ToList())
            {
                services.Remove(d);
            }
            services.AddDbContextFactory<PayLinkDbContext>(o => o.UseNpgsql(_db.GetConnectionString()));
        });

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PayLinkDbContext>();
            await db.Database.MigrateAsync();

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO accounts ("Id", "FullName", "Email", "PhoneNumber", "PasswordHash", "Role", "Status", "VerificationLevel", "CreatedAt")
                VALUES ({TestActorId}, 'Test Admin', 'admin@test.local', '+201000000000', 'hash', 'Admin', 'Active', 'Verified', {DateTimeOffset.UtcNow})
                ON CONFLICT ("Id") DO NOTHING;
            """);
        }

        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    private static object NewAccount(string? email = null, string? phone = null) => new
    {
        fullName = "Test User",
        email = email ?? $"{Guid.NewGuid():N}@example.com",
        phoneNumber = phone ?? $"+2010{Random.Shared.Next(10000000, 99999999)}",
        password = "Passw0rd!",
        role = "Customer"
    };

    private async Task<Guid> RegisterAsync()
    {
        var res = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount());
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> TopUpAsync(Guid id, decimal amount, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounts/{id}/wallet/top-ups/card")
        { Content = JsonContent.Create(new { amount, cardToken = "tok_test_visa" }) };
        req.Headers.Add("Idempotency-Key", key);
        return _client.SendAsync(req);
    }

    private async Task<decimal> AvailableAsync(Guid id)
    {
        using var doc = JsonDocument.Parse(
            await _client.GetStringAsync($"/api/v1/accounts/{id}/wallet"));
        return doc.RootElement.GetProperty("availableBalance").GetDecimal();
    }

    [Fact]
    public async Task Register_CreatesBasicAccount_WithEmptyWallet()
    {
        var id = await RegisterAsync();
        Assert.Equal(0m, await AvailableAsync(id));
    }

    [Fact]
    public async Task TopUp_SameKeyTwice_CreditsOnce()
    {
        var id = await RegisterAsync();

        using var first = await TopUpAsync(id, 100m, "key-same");
        using var second = await TopUpAsync(id, 100m, "key-same");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(100m, await AvailableAsync(id));
    }

    [Fact]
    public async Task TopUp_DifferentKeys_CreditTwice()
    {
        var id = await RegisterAsync();
        using var a = await TopUpAsync(id, 100m, "key-a");
        using var b = await TopUpAsync(id, 100m, "key-b");
        Assert.Equal(200m, await AvailableAsync(id));
    }

    [Fact]
    public async Task TopUp_BlockedAccount_ReturnsForbidden_AndBalanceUnchanged()
    {
        var id = await RegisterAsync();
        using var block = await _client.PostAsJsonAsync(
            $"/api/v1/accounts/{id}/block", new { reason = "test" });
        Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);

        using var res = await TopUpAsync(id, 100m, "key-blocked");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(0m, await AvailableAsync(id));
    }

    [Fact]
    public async Task GetAccount_Unknown_ReturnsNotFound()
    {
        using var res = await _client.GetAsync($"/api/v1/accounts/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}