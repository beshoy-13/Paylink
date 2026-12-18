using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Repositories;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

// Hard Case 4
[Collection("Postgres")]
public class WalletConcurrencyTests(PostgresFixture postgres)
{
    [Fact]
    public async Task PlaceHold_TwoAtOnce_OnlyOneSucceedsAndBalanceNeverGoesNegative()
    {
        for (var i = 0; i < 20; i++)
        {
            var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
            await using (var seedDb = postgres.CreateDbContext())
            {
                seedDb.AddRange(account, wallet,
                    WalletBalanceTests.Entry(wallet.Id, 100m, LedgerEntryType.TopUp));
                await seedDb.SaveChangesAsync();
            }

            async Task<WalletResult> TryHoldAsync()
            {
                await using var db = postgres.CreateDbContext();
                return await new WalletService(new WalletRepository(db), new EfAuditLogger(db))
                    .PlaceHoldAsync(wallet.Id, Guid.NewGuid(), Money.Of(60m));
            }

            var results = await Task.WhenAll(TryHoldAsync(), TryHoldAsync());

            Assert.Equal(1, results.Count(r => r.Succeeded));
            Assert.Contains(results, r => r.Failure == WalletFailure.InsufficientFunds);

            await using var readDb = postgres.CreateDbContext();
            var balances = await new WalletService(new WalletRepository(readDb), new EfAuditLogger(readDb))
                .GetBalancesAsync(wallet.Id);
            Assert.Equal(Money.Of(40m), balances!.AvailableBalance);
            Assert.Equal(Money.Of(60m), balances.HeldBalance);
        }
    }

    [Fact]
    public async Task ReleaseAndComplete_AtOnce_OnlyOneSucceeds()
    {
        for (var i = 0; i < 20; i++)
        {
            var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
            var (systemAccount, systemWallet) =
                WalletBalanceTests.NewAccountWithWallet(AccountRole.System);
            var paymentId = Guid.NewGuid();
            var hold = new Hold(customerWallet.Id, paymentId, Money.Of(102m), DateTimeOffset.UtcNow);

            await using (var seedDb = postgres.CreateDbContext())
            {
                seedDb.AddRange(customerAccount, customerWallet, systemAccount, systemWallet, hold,
                    WalletBalanceTests.Entry(customerWallet.Id, 200m, LedgerEntryType.TopUp),
                    WalletBalanceTests.Entry(customerWallet.Id, 102m, LedgerEntryType.Hold,
                                            paymentId: paymentId));
                await seedDb.SaveChangesAsync();
            }

            async Task<WalletResult> ReleaseAsync()
            {
                await using var db = postgres.CreateDbContext();
                return await new WalletService(new WalletRepository(db), new EfAuditLogger(db)).ReleaseHoldAsync(paymentId);
            }

            async Task<WalletResult> CompleteAsync()
            {
                await using var db = postgres.CreateDbContext();
                return await new WalletService(new WalletRepository(db), new EfAuditLogger(db))
                    .CompleteHoldAsync(paymentId, Money.Of(100m), Money.Of(2m), Money.Zero, null);
            }

            var results = await Task.WhenAll(ReleaseAsync(), CompleteAsync());

            Assert.Equal(1, results.Count(r => r.Succeeded));

            await using var readDb = postgres.CreateDbContext();
            var closing = await readDb.Set<LedgerEntry>()
                .Where(e => e.PaymentId == paymentId
                        && (e.EntryType == LedgerEntryType.Release
                        || e.EntryType == LedgerEntryType.FinalCharge))
                .ToListAsync();
            Assert.Single(closing);   // the money was released OR charged, never both
        }
    }
}