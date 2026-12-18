using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace PayLink.Infrastructure.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container =
       new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public string ConnectionString => _container.GetConnectionString();

    public PayLinkDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .Options;
        return new PayLinkDbContext(options);
    }
}