using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class AccountsPersistenceTests : IAsyncLifetime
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

    private async Task<JsonElement> RegisterAsync()
    {
        using var res = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount());
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {body}");
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task Register_CreatesBasicActiveAccount()
    {
        var account = await RegisterAsync();

        Assert.Equal("Basic", account.GetProperty("verificationLevel").GetString());
        Assert.Equal("Active", account.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Register_Response_NeverContainsPasswordData()
    {
        using var res = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount());
        var text = await res.Content.ReadAsStringAsync();

        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_DuplicateEmail_ReturnsConflict()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        using var first = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount(email: email));
        using var second = await _client.PostAsJsonAsync("/api/v1/accounts", NewAccount(email: email));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Verify_UpgradesBasicToVerified()
    {
        var id = (await RegisterAsync()).GetProperty("id").GetGuid();

        using var res = await _client.PostAsync($"/api/v1/accounts/{id}/verification", null);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Verified", body.GetProperty("verificationLevel").GetString());
    }

    [Fact]
    public async Task Block_ThenUnblock_ChangesStatus()
    {
        var id = (await RegisterAsync()).GetProperty("id").GetGuid();

        using var block = await _client.PostAsJsonAsync($"/api/v1/accounts/{id}/block", new { reason = "test" });
        Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
        Assert.Contains("Blocked", await _client.GetStringAsync($"/api/v1/accounts/{id}"));

        using var unblock = await _client.PostAsync($"/api/v1/accounts/{id}/unblock", null);
        Assert.Equal(HttpStatusCode.NoContent, unblock.StatusCode);
        Assert.Contains("Active", await _client.GetStringAsync($"/api/v1/accounts/{id}"));
    }

    [Fact]
    public async Task GetAccount_Unknown_ReturnsNotFound()
    {
        using var res = await _client.GetAsync($"/api/v1/accounts/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}