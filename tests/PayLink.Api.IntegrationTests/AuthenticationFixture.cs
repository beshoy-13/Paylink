using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class AuthenticationFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();

    private WebApplicationFactory<Program> _factory = default!;

    public string ConnectionString => _db.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        _factory = ApiTestHost.CreateFactory(authenticate: false, configure: services =>
        {
            var old = services.Single(s => s.ServiceType == typeof(DbContextOptions<PayLinkDbContext>));
            services.Remove(old);
            services.AddDbContext<PayLinkDbContext>(o => o.UseNpgsql(_db.GetConnectionString()));
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PayLinkDbContext>();
        await db.Database.MigrateAsync();
    }

    public HttpClient CreateClient() => _factory.CreateClient();

    public async Task BlockAccountAsync(Guid accountId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PayLinkDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE accounts SET \"Status\" = 'Blocked' WHERE \"Id\" = {accountId}");
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class AuthenticationCollection : ICollectionFixture<AuthenticationFixture>
{
    public const string Name = "Authentication API";
}
