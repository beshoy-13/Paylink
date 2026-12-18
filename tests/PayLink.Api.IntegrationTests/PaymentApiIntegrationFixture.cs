using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel;

using Testcontainers.PostgreSql;

namespace PayLink.Api.IntegrationTests;

public sealed class PaymentApiIntegrationFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container =
        new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using PayLinkDbContext db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public PayLinkDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new PayLinkDbContext(options);
    }

    public async Task<SeededCustomer> SeedFundedCustomerWalletAsync(decimal amount)
    {
        await using PayLinkDbContext db = CreateDbContext();

        var accountId = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string email = $"{accountId:N}@test.paylink.local";
        string phone = accountId.ToString("N")[..12];
        decimal amountValue = Money.Of(amount).Amount;

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO accounts ("Id", "FullName", "Email", "PhoneNumber", "PasswordHash", "Role", "VerificationLevel", "Status", "CreatedAt")
            VALUES ({accountId}, {"API Integration User"}, {email}, {phone}, {"test-password-hash"}, {"Customer"}, {"Basic"}, {"Active"}, {now});
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO wallets ("Id", "AccountId", "Version")
            VALUES ({walletId}, {accountId}, {0});
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ledger_entries ("Id", "WalletId", "TopUpId", "PaymentId", "RefundRequestId", "Amount", "EntryType", "Description", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {walletId}, {null}, {null}, {null}, {amountValue}, {"TopUp"}, {"Integration test opening credit"}, {now});
            """);

        return new SeededCustomer(accountId, walletId);
    }
}

[CollectionDefinition("PaymentApiIntegration")]
public sealed class PaymentApiIntegrationCollection : ICollectionFixture<PaymentApiIntegrationFixture> { }