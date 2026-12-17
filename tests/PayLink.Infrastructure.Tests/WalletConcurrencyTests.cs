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
                return await new WalletService(new WalletRepository(db))
                    .PlaceHoldAsync(wallet.Id, Guid.NewGuid(), Money.Of(60m));
            }

            var results = await Task.WhenAll(TryHoldAsync(), TryHoldAsync());

            Assert.Equal(1, results.Count(r => r.Succeeded));
            Assert.Contains(results, r => r.Failure == WalletFailure.InsufficientFunds);

            await using var readDb = postgres.CreateDbContext();
            var balances = await new WalletService(new WalletRepository(readDb))
                .GetBalancesAsync(wallet.Id);
            Assert.Equal(Money.Of(40m), balances!.AvailableBalance);
            Assert.Equal(Money.Of(60m), balances.HeldBalance);
        }
    }
}