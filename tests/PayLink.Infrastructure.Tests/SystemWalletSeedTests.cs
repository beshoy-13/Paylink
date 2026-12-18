using Microsoft.EntityFrameworkCore;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class SystemWalletSeedTests(PostgresFixture postgres)
{
    [Fact]
    public async Task MigratedDatabase_ContainsTheSeededSystemWallet()
    {
        await using var db = postgres.CreateDbContext();

        var count = await db.Database
            .SqlQuery<int>($"""
                SELECT COUNT(*)::int AS "Value"
                FROM wallets
                WHERE "Id" = '00000000-0000-0000-0000-000000000002'
                """)
            .SingleAsync();

        Assert.Equal(1, count);
    }
}