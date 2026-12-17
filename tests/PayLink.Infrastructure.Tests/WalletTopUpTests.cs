using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Repositories;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class TopUpTests(PostgresFixture postgres)
{
    [Fact]
    public async Task CardTopUp_Repeated_CreditsOnce()
    {
        var wallet = await SeedAsync();
        var topUpId = Guid.NewGuid();

        var first = await CardAsync(topUpId, wallet.Id, 50m);
        var second = await CardAsync(topUpId, wallet.Id, 50m);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(Money.Of(50m), await AvailableAsync(wallet.Id));
        Assert.Single(await EntriesAsync(topUpId));
    }

    [Fact]
    public async Task CardTopUp_Declined_IsFailedWithNoLedgerEntry()
    {
        var wallet = await SeedAsync();
        var topUpId = Guid.NewGuid();

        var result = await CardAsync(topUpId, wallet.Id, 50m, SimulatedCardGateway.DeclinedToken);

        Assert.Equal(WalletFailure.CardDeclined, result.Failure);
        Assert.Empty(await EntriesAsync(topUpId));
        await using var db = postgres.CreateDbContext();
        var topUp = await db.Set<TopUp>().SingleAsync(t => t.Id == topUpId);
        Assert.Equal(TopUpStatus.Failed, topUp.Status);
    }

    [Fact]
    public async Task AgentCash_MovesMoneyWithTwoEntries()
    {
        var agent = await SeedAsync(AccountRole.Agent, 100m);
        var customer = await SeedAsync();
        var topUpId = Guid.NewGuid();

        var result = await AgentCashAsync(topUpId, customer.Id, 40m, agent.AccountId);

        Assert.True(result.Succeeded);
        Assert.Equal(Money.Of(60m), await AvailableAsync(agent.Id));
        Assert.Equal(Money.Of(40m), await AvailableAsync(customer.Id));
        Assert.Equal(2, (await EntriesAsync(topUpId)).Count);
    }

    [Fact]
    public async Task TopUp_BlockedAccount_SavesNothing()
    {
        var wallet = await SeedAsync();
        await using (var db = postgres.CreateDbContext())
        {
            await db.Set<Account>().Where(a => a.Id == wallet.AccountId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AccountStatus.Blocked));
        }
        var topUpId = Guid.NewGuid();

        var result = await CardAsync(topUpId, wallet.Id, 50m);

        Assert.Equal(WalletFailure.AccountBlocked, result.Failure);
        await using var readDb = postgres.CreateDbContext();
        Assert.False(await readDb.Set<TopUp>().AnyAsync(t => t.Id == topUpId));
    }

    [Fact]
    public async Task AgentCash_TwoAtOnce_AgentNeverGoesNegative()
    {
        for (var i = 0; i < 20; i++)
        {
            var agent = await SeedAsync(AccountRole.Agent, 100m);
            var first = await SeedAsync();
            var second = await SeedAsync();

            var results = await Task.WhenAll(
                AgentCashAsync(Guid.NewGuid(), first.Id, 80m, agent.AccountId),
                AgentCashAsync(Guid.NewGuid(), second.Id, 80m, agent.AccountId));

            Assert.True(
    results.Count(r => r.Succeeded) == 1,
    $"Failures: {string.Join(", ", results.Select(r => r.Succeeded ? "OK" : r.Failure.ToString()))}");
            Assert.Contains(results, r => r.Failure == WalletFailure.InsufficientFunds);
            Assert.Equal(Money.Of(20m), await AvailableAsync(agent.Id));
        }
    }

    [Fact]
    public async Task CardTopUp_SameIdAtOnce_CreditsOnce()
    {
        for (var i = 0; i < 20; i++)
        {
            var wallet = await SeedAsync();
            var topUpId = Guid.NewGuid();

            var results = await Task.WhenAll(
                CardAsync(topUpId, wallet.Id, 50m),
                CardAsync(topUpId, wallet.Id, 50m));

            Assert.All(results, r => Assert.True(r.Succeeded));
            Assert.Equal(Money.Of(50m), await AvailableAsync(wallet.Id));
        }
    }

    /* --- Helpers --- */

    private async Task<Wallet> SeedAsync(AccountRole role = AccountRole.Customer, decimal balance = 0m)
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet(role);
        await using var db = postgres.CreateDbContext();
        db.AddRange(account, wallet);
        if (balance > 0m)
            db.Add(WalletBalanceTests.Entry(wallet.Id, balance, LedgerEntryType.TopUp));
        await db.SaveChangesAsync();
        return wallet;
    }

    private async Task<WalletResult> CardAsync(
        Guid topUpId, Guid walletId, decimal amount, string token = "tok_ok")
    {
        await using var db = postgres.CreateDbContext();
        return await new WalletService(new WalletRepository(db), new EfAuditLogger(db))
            .TopUpAsync(topUpId, walletId, Money.Of(amount), TopUpMethod.Card, null, token);
    }

    private async Task<WalletResult> AgentCashAsync(
        Guid topUpId, Guid walletId, decimal amount, Guid agentId)
    {
        await using var db = postgres.CreateDbContext();
        return await new WalletService(new WalletRepository(db), new EfAuditLogger(db))
            .TopUpAsync(topUpId, walletId, Money.Of(amount), TopUpMethod.AgentCash, agentId, null);
    }

    private async Task<Money> AvailableAsync(Guid walletId)
    {
        await using var db = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(db), new EfAuditLogger(db)).GetBalancesAsync(walletId);
        return balances!.AvailableBalance;
    }

    private async Task<List<LedgerEntry>> EntriesAsync(Guid topUpId)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<LedgerEntry>().Where(e => e.TopUpId == topUpId).ToListAsync();
    }
}