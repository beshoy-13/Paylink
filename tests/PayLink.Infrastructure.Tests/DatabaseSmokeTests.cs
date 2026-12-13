using Microsoft.EntityFrameworkCore;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class DatabaseSmokeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migrations_CreateAccountsWalletsAndLedgerTables()
    {
        await using var db = postgres.CreateDbContext();

        var count = await db.Database
            .SqlQuery<int>($"""
                SELECT COUNT(*)::int AS "Value"
                FROM information_schema.tables
                WHERE table_schema = 'public'
                  AND table_name IN ('accounts', 'wallets', 'ledger_entries')
                """)
            .SingleAsync();

        Assert.Equal(3, count);
    }
}