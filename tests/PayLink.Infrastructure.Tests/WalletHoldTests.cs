using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Repositories;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class WalletHoldTests(PostgresFixture postgres)
{
    [Fact]
    public async Task PlaceHold_WithEnoughFunds_MovesMoneyFromAvailableToHeld()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(account, wallet,
                WalletBalanceTests.Entry(wallet.Id, 100m, LedgerEntryType.TopUp));
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.PlaceHoldAsync(wallet.Id, Guid.NewGuid(), Money.Of(30m));

        Assert.True(result.Succeeded);

        await using var readDb = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(readDb))
            .GetBalancesAsync(wallet.Id);
        Assert.Equal(Money.Of(70m), balances!.AvailableBalance);
        Assert.Equal(Money.Of(30m), balances.HeldBalance);
    }

    [Fact]
    public async Task PlaceHold_WithoutEnoughFunds_HoldFailsWithInsufficientFund()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(account, wallet,
                WalletBalanceTests.Entry(wallet.Id, 50m, LedgerEntryType.TopUp));
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.PlaceHoldAsync(wallet.Id, Guid.NewGuid(), Money.Of(60m));

        Assert.Equal(WalletResult.Failed(WalletFailure.InsufficientFunds), result);

        await using var readDb = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(readDb))
            .GetBalancesAsync(wallet.Id);
        Assert.Equal(Money.Of(50m), balances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), balances.HeldBalance);

    }

    [Fact]
    public async Task PlaceHold_SamePaymentDifferentAmounts_ReturnsHoldMismatchFailure()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(account, wallet,
                WalletBalanceTests.Entry(wallet.Id, 100m, LedgerEntryType.TopUp));
            await seedDb.SaveChangesAsync();
        }

        var paymentId = Guid.NewGuid();


        await using (var firstActDb = postgres.CreateDbContext())
        {
            var firstService = new WalletService(new WalletRepository(firstActDb));
            var firstRequest = await firstService.PlaceHoldAsync(wallet.Id, paymentId, Money.Of(30m));
            Assert.True(firstRequest.Succeeded);

        }

        await using (var secondActDb = postgres.CreateDbContext())
        {
            var secondService = new WalletService(new WalletRepository(secondActDb));
            var secondRequest = await secondService.PlaceHoldAsync(wallet.Id, paymentId, Money.Of(60m));
            Assert.Equal(WalletResult.Failed(WalletFailure.HoldMismatch), secondRequest);

        }

        await using var readDb = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(readDb))
            .GetBalancesAsync(wallet.Id);
        Assert.Equal(Money.Of(70m), balances!.AvailableBalance);
        Assert.Equal(Money.Of(30m), balances.HeldBalance);
    }

    [Fact]
    public async Task PlaceHold_UnknownWallet_FailsWithWalletNotFound()
    {

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.PlaceHoldAsync(Guid.NewGuid(), Guid.NewGuid(), Money.Of(30m));

        Assert.Equal(result, WalletResult.Failed(WalletFailure.WalletNotFound));

    }

    [Fact]
    public async Task ReleaseHold_HeldIsReleased_HeldMoneyReturnsToAvailableBalance()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(wallet.Id, paymentId, Money.Of(50m), DateTimeOffset.UtcNow);
        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(account, wallet, hold,
                WalletBalanceTests.Entry(wallet.Id, 100m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(wallet.Id, 50m, LedgerEntryType.Hold));
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.ReleaseHoldAsync(paymentId);

        Assert.True(result.Succeeded);

        await using var readDb = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(readDb))
            .GetBalancesAsync(wallet.Id);
        Assert.Equal(Money.Of(100m), balances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), balances.HeldBalance);
    }

    [Fact]
    public async Task ReleaseHold_CalledTwice_LeavesBalanceUnchanged()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(wallet.Id, paymentId, Money.Of(50m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(
                account,
                wallet,
                hold,
                WalletBalanceTests.Entry(wallet.Id, 100m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(wallet.Id, 50m, LedgerEntryType.Hold));
            await seedDb.SaveChangesAsync();
        }

        await using (var firstActDb = postgres.CreateDbContext())
        {
            var firstResult = await new WalletService(new WalletRepository(firstActDb))
                .ReleaseHoldAsync(paymentId);
            Assert.True(firstResult.Succeeded);
        }

        await using (var secondActDb = postgres.CreateDbContext())
        {
            var secondResult = await new WalletService(new WalletRepository(secondActDb))
                .ReleaseHoldAsync(paymentId);
            Assert.True(secondResult.Succeeded);
        }

        await using var readDb = postgres.CreateDbContext();
        var balances = await new WalletService(new WalletRepository(readDb))
            .GetBalancesAsync(wallet.Id);
        Assert.Equal(Money.Of(100m), balances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), balances.HeldBalance);
    }

    [Fact]
    public async Task ReleaseHold_NoHoldExists_ReturnsHoldNotFound()
    {
        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.ReleaseHoldAsync(Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal(WalletFailure.HoldNotFound, result.Failure);
    }

    [Fact]
    public async Task ReleaseHold_HoldAlreadyCompleted_ReturnsHoldAlreadyCompleted()
    {
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(wallet.Id, paymentId, Money.Of(50m), DateTimeOffset.UtcNow);
        hold.MarkCompleted(DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(account, wallet, hold);
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.ReleaseHoldAsync(paymentId);

        Assert.False(result.Succeeded);
        Assert.Equal(WalletFailure.HoldAlreadyCompleted, result.Failure);
    }

    [Fact]
    public async Task CompleteHold_CustomerDirectPayment_ChargesCustomerAndCreditsSystemFee()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var (systemAccount, systemWallet) = WalletBalanceTests.NewAccountWithWallet(AccountRole.System);
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(102m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(
                customerAccount,
                customerWallet,
                systemAccount,
                systemWallet,
                hold,
                WalletBalanceTests.Entry(customerWallet.Id, 200m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(customerWallet.Id, 102m, LedgerEntryType.Hold));
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.CompleteHoldAsync(
            paymentId,
            billAmount: Money.Of(100m),
            fee: Money.Of(2m),
            commission: Money.Zero,
            agentId: null);

        Assert.True(result.Succeeded, $"Failed with: {result.Failure}");

        await using var readDb = postgres.CreateDbContext();
        var readService = new WalletService(new WalletRepository(readDb));

        var customerBalances = await readService.GetBalancesAsync(customerWallet.Id);
        Assert.Equal(Money.Of(98m), customerBalances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), customerBalances.HeldBalance);

        var feeEntries = await EntriesForPaymentAsync(paymentId, LedgerEntryType.FeeIncome);
        Assert.Equal(Money.Of(2m), Assert.Single(feeEntries).Amount);
    }

    [Fact]
    public async Task CompleteHold_AgentAssistedPayment_SplitsFeeBetweenSystemAndAgent()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var (systemAccount, systemWallet) = WalletBalanceTests.NewAccountWithWallet(AccountRole.System);
        var (agentAccount, agentWallet) = WalletBalanceTests.NewAccountWithWallet(AccountRole.Agent);
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(105m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(
                customerAccount,
                customerWallet,
                systemAccount,
                systemWallet,
                agentAccount,
                agentWallet,
                hold,
                WalletBalanceTests.Entry(customerWallet.Id, 200m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(customerWallet.Id, 105m, LedgerEntryType.Hold));
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.CompleteHoldAsync(
            paymentId,
            billAmount: Money.Of(100m),
            fee: Money.Of(5m),
            commission: Money.Of(2m),
            agentId: agentAccount.Id);

        Assert.True(result.Succeeded);

        await using var readDb = postgres.CreateDbContext();
        var readService = new WalletService(new WalletRepository(readDb));

        var customerBalances = await readService.GetBalancesAsync(customerWallet.Id);
        Assert.Equal(Money.Of(95m), customerBalances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), customerBalances.HeldBalance);

        var feeEntries = await EntriesForPaymentAsync(paymentId, LedgerEntryType.FeeIncome);
        Assert.Equal(Money.Of(3m), Assert.Single(feeEntries).Amount);

        var agentBalances = await readService.GetBalancesAsync(agentWallet.Id);
        Assert.Equal(Money.Of(2m), agentBalances!.AvailableBalance);
    }

    [Fact]
    public async Task CompleteHold_CalledTwice_LeavesBalancesUnchanged()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var (systemAccount, systemWallet) = WalletBalanceTests.NewAccountWithWallet(AccountRole.System);
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(102m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(
                customerAccount,
                customerWallet,
                systemAccount,
                systemWallet,
                hold,
                WalletBalanceTests.Entry(customerWallet.Id, 200m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(customerWallet.Id, 102m, LedgerEntryType.Hold));
            await seedDb.SaveChangesAsync();
        }

        await using (var firstActDb = postgres.CreateDbContext())
        {
            var firstResult = await new WalletService(new WalletRepository(firstActDb))
                .CompleteHoldAsync(paymentId, Money.Of(100m), Money.Of(2m), Money.Zero, null);
            Assert.True(firstResult.Succeeded);
        }

        await using (var secondActDb = postgres.CreateDbContext())
        {
            var secondResult = await new WalletService(new WalletRepository(secondActDb))
                .CompleteHoldAsync(paymentId, Money.Of(100m), Money.Of(2m), Money.Zero, null);
            Assert.True(secondResult.Succeeded);
        }

        await using var readDb = postgres.CreateDbContext();
        var readService = new WalletService(new WalletRepository(readDb));

        var customerBalances = await readService.GetBalancesAsync(customerWallet.Id);
        Assert.Equal(Money.Of(98m), customerBalances!.AvailableBalance);
        Assert.Equal(Money.Of(0m), customerBalances.HeldBalance);

        var feeEntries = await EntriesForPaymentAsync(paymentId, LedgerEntryType.FeeIncome);
        Assert.Equal(Money.Of(2m), Assert.Single(feeEntries).Amount);
    }

    [Fact]
    public async Task CompleteHold_NoHoldExists_ReturnsHoldNotFound()
    {
        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.CompleteHoldAsync(
            Guid.NewGuid(), Money.Of(100m), Money.Of(2m), Money.Zero, null);

        Assert.False(result.Succeeded);
        Assert.Equal(WalletFailure.HoldNotFound, result.Failure);
    }

    [Fact]
    public async Task CompleteHold_HoldAlreadyReleased_ReturnsHoldAlreadyReleased()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(102m), DateTimeOffset.UtcNow);
        hold.MarkReleased(DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(customerAccount, customerWallet, hold);
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.CompleteHoldAsync(
            paymentId, Money.Of(100m), Money.Of(2m), Money.Zero, null);

        Assert.False(result.Succeeded);
        Assert.Equal(WalletFailure.HoldAlreadyReleased, result.Failure);
    }

    [Fact]
    public async Task CompleteHold_InvalidAmountsOrMissingAgentForCommission_ReturnsInvalidAmount()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(105m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(customerAccount, customerWallet, hold);
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        // billAmount + fee != hold.Amount
        var mismatchResult = await service.CompleteHoldAsync(
            paymentId, Money.Of(100m), Money.Of(2m), Money.Zero, null);
        Assert.False(mismatchResult.Succeeded);
        Assert.Equal(WalletFailure.InvalidAmount, mismatchResult.Failure);

        // commission > fee (6 > 5)
        var highCommissionResult = await service.CompleteHoldAsync(
            paymentId, Money.Of(100m), Money.Of(5m), Money.Of(6m), Guid.NewGuid());
        Assert.False(highCommissionResult.Succeeded);
        Assert.Equal(WalletFailure.InvalidAmount, highCommissionResult.Failure);

        // commission > 0 with null agentId
        var missingAgentIdResult = await service.CompleteHoldAsync(
            paymentId, Money.Of(100m), Money.Of(5m), Money.Of(2m), null);
        Assert.False(missingAgentIdResult.Succeeded);
        Assert.Equal(WalletFailure.InvalidAmount, missingAgentIdResult.Failure);
    }

    [Fact]
    public async Task CompleteHold_SystemOrAgentWalletMissing_ReturnsWalletNotFoundAndLeavesHoldActive()
    {
        var (customerAccount, customerWallet) = WalletBalanceTests.NewAccountWithWallet();
        var paymentId = Guid.NewGuid();
        var hold = new Hold(customerWallet.Id, paymentId, Money.Of(105m), DateTimeOffset.UtcNow);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(customerAccount, customerWallet, hold);
            await seedDb.SaveChangesAsync();
        }

        await using var actDb = postgres.CreateDbContext();
        var service = new WalletService(new WalletRepository(actDb));

        var result = await service.CompleteHoldAsync(
            paymentId, Money.Of(100m), Money.Of(5m), Money.Of(2m), Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal(WalletFailure.WalletNotFound, result.Failure);

        // Verify the hold remained Active and no ledger entries were written
        await using var readDb = postgres.CreateDbContext();
        var repository = new WalletRepository(readDb);
        Assert.Equal(HoldStatus.Held, (await repository.GetHoldByPaymentIdAsync(paymentId))!.Status);
        Assert.Empty(await repository.GetEntriesAsync(customerWallet.Id));
    }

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

    /* -- Helpers -- */
    private async Task<List<LedgerEntry>> EntriesForPaymentAsync(Guid paymentId, LedgerEntryType type)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<LedgerEntry>()
            .Where(e => e.PaymentId == paymentId && e.EntryType == type)
            .ToListAsync();
    }
}