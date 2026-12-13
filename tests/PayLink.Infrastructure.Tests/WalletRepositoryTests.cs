using PayLink.Accounts;
using PayLink.Infrastructure.Repositories;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class WalletBalanceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task GetBalances_AfterTopUpAndHold_ReturnsAvailableAndHeld()
    {
        await using var db = postgres.CreateDbContext();

        var id = Guid.NewGuid();
        var account = new Account(
            id,
            "Test User",
            $"{id:N}@test.com",
            id.ToString("N"),
            "hash",
            AccountRole.Customer,
            VerificationLevel.Basic,
            AccountStatus.Active,
            DateTimeOffset.UtcNow);

        var wallet_id = Guid.NewGuid();
        var wallet = new Wallet(wallet_id, id);
        var topUp  = new LedgerEntry(wallet_id, Money.Of(200.00m), LedgerEntryType.TopUp, DateTimeOffset.Now, new Guid(), null , null , "New topup for 200 pounds");
        var hold   = new LedgerEntry(wallet_id, Money.Of(50.25m), LedgerEntryType.Hold, DateTimeOffset.Now, null, new Guid(), null , "New hold for 50 pounds");;

        db.AddRange(account, wallet, topUp, hold);
        await db.SaveChangesAsync();

        var walletService = new WalletService(new WalletRepository(db));

        var balances = await walletService.GetBalancesAsync(wallet.Id);

        Assert.NotNull(balances);
        Assert.Equal(Money.Of(149.75m), balances.AvailableBalance);
        Assert.Equal(Money.Of(50.25m), balances.HeldBalance);
    }
}