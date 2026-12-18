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
        var (account, wallet) = NewAccountWithWallet();
        var topUp = new TopUp(
            Guid.NewGuid(), wallet.Id, account.Id, Money.Of(200.00m),
            TopUpMethod.Card, TopUpStatus.Completed, "tok_ok", DateTimeOffset.UtcNow);

        await SeedAsync(
            account, wallet, topUp,
            Entry(wallet.Id, 200.00m, LedgerEntryType.TopUp,
                  topUpId: topUp.Id, description: "Top-up of 200"),
            Entry(wallet.Id, 50.25m, LedgerEntryType.Hold,
                  paymentId: Guid.NewGuid(), description: "Hold of 50.25"));

        await using var readDb = postgres.CreateDbContext();
        var walletService = new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb));

        var balances = await walletService.GetBalancesAsync(wallet.Id);

        Assert.NotNull(balances);
        Assert.Equal(Money.Of(149.75m), balances.AvailableBalance);
        Assert.Equal(Money.Of(50.25m), balances.HeldBalance);
    }

    [Fact]
    public async Task GetBalances_UnknownWallet_ReturnsNull()
    {
        await using var readDb = postgres.CreateDbContext();
        var walletService = new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb));

        var balances = await walletService.GetBalancesAsync(Guid.NewGuid());

        Assert.Null(balances);
    }

    [Fact]
    public async Task GetBalances_WalletWithNoEntries_ReturnsZeroBalances()
    {
        var (account, wallet) = NewAccountWithWallet();

        await SeedAsync(account, wallet);

        await using var readDb = postgres.CreateDbContext();
        var walletService = new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb));

        var balances = await walletService.GetBalancesAsync(wallet.Id);

        Assert.NotNull(balances);
        Assert.Equal(Money.Zero, balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public async Task GetBalances_EntriesOfAnotherWallet_AreIgnored()
    {
        var (accountA, walletA) = NewAccountWithWallet();
        var (accountB, walletB) = NewAccountWithWallet();

        await SeedAsync(
            accountA, walletA,
            accountB, walletB,
            Entry(walletA.Id, 100m, LedgerEntryType.TopUp),
            Entry(walletB.Id, 500m, LedgerEntryType.TopUp),
            Entry(walletB.Id, 200m, LedgerEntryType.Hold));

        await using var readDb = postgres.CreateDbContext();
        var walletService = new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb));

        var balances = await walletService.GetBalancesAsync(walletA.Id);

        Assert.NotNull(balances);
        Assert.Equal(Money.Of(100m), balances.AvailableBalance);
        Assert.Equal(Money.Zero, balances.HeldBalance);
    }

    [Fact]
    public async Task GetBalances_AfterReleaseAndFinalCharge_AppliesEachEntryEffect()
    {
        var (account, wallet) = NewAccountWithWallet();

        // Top up 200, hold 50 and 30, release the 50, charge the 30.
        await SeedAsync(
            account, wallet,
            Entry(wallet.Id, 200m, LedgerEntryType.TopUp),
            Entry(wallet.Id, 50m, LedgerEntryType.Hold),
            Entry(wallet.Id, 30m, LedgerEntryType.Hold),
            Entry(wallet.Id, 50m, LedgerEntryType.Release),
            Entry(wallet.Id, 30m, LedgerEntryType.FinalCharge));

        await using var readDb = postgres.CreateDbContext();
        var walletService = new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb));

        var balances = await walletService.GetBalancesAsync(wallet.Id);

        Assert.NotNull(balances);
        Assert.Equal(Money.Of(170m), balances.AvailableBalance);   // 200 - 30 charged
        Assert.Equal(Money.Zero, balances.HeldBalance);            // both holds resolved
    }

    // ---------- helpers ----------

    internal static (Account Account, Wallet Wallet) NewAccountWithWallet(AccountRole role = AccountRole.Customer)
    {
        var accountId = Guid.NewGuid();
        var account = new Account(
            accountId,
            "Test User",
            $"{accountId:N}@test.com",
            accountId.ToString("N"),
            "hash",
            role,
            VerificationLevel.Basic,
            AccountStatus.Active,
            DateTimeOffset.UtcNow);

        return (account, new Wallet(Guid.NewGuid(), accountId, 0));
    }

    internal static LedgerEntry Entry(
        Guid walletId,
        decimal amount,
        LedgerEntryType type,
        Guid? topUpId = null,
        Guid? paymentId = null,
        string? description = null)
        => new(walletId, Money.Of(amount), type, DateTimeOffset.UtcNow,
               topUpId, paymentId, null, description);

    // Saves rows using its own context, so each test reads back through a fresh one.
    internal async Task SeedAsync(params object[] entities)
    {
        await using var db = postgres.CreateDbContext();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }
}