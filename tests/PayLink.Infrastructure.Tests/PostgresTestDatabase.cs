using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Tests;

/// <summary>
/// Real PostgreSQL database for persistence tests.
/// Set PAYLINK_TEST_DB to a connection string to enable these tests, for
/// example: Host=localhost;Port=5433;Database=paylink_test;Username=postgres;Password=postgres
/// The database name must end with "_test" because the fixture deletes it.
/// </summary>
internal sealed class PostgresTestDatabase
{
    public static string? ConnectionString =>
        Environment.GetEnvironmentVariable("PAYLINK_TEST_DB");

    public static bool IsAvailable => !string.IsNullOrWhiteSpace(ConnectionString);

    public static PayLinkDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options);

    public static async Task ResetAsync()
    {
        EnsureTestDatabaseName();

        await using var context = CreateContext();
        await context.Database.EnsureDeletedAsync();
        await context.Database.MigrateAsync();
    }

    private static void EnsureTestDatabaseName()
    {
        var databaseName = new Npgsql.NpgsqlConnectionStringBuilder(ConnectionString)
            .Database;

        if (databaseName is null ||
            !databaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "PAYLINK_TEST_DB must point to a database whose name ends with '_test'.");
        }
    }
}