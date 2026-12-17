using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using PayLink.Accounts;
using PayLink.Catalog;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public sealed class ReconciliationPersistenceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task HardCase7_UsesPersistedPaymentAndLeavesPaymentAndWalletLedgerUnchanged()
    {
        Guid billerId = Guid.NewGuid();
        Guid serviceId = Guid.NewGuid();
        var (account, wallet) = WalletBalanceTests.NewAccountWithWallet();
        DateTimeOffset createdAt = new(2026, 3, 20, 12, 0, 0, TimeSpan.Zero);
        var payment = new Payment(
            Guid.NewGuid(),
            account.Id,
            null,
            serviceId,
            Money.Of(350m),
            Money.Zero,
            Money.Of(350m),
            createdAt,
            "HARD-CASE-7");
        payment.TransitionTo(PaymentStatus.FundsHeld);
        payment.TransitionTo(PaymentStatus.SentToBiller);
        payment.TransitionTo(PaymentStatus.Failed, "Biller failure");

        await using var db = postgres.CreateDbContext();
        db.AddRange(
            account,
            wallet,
            WalletBalanceTests.Entry(wallet.Id, 500m, LedgerEntryType.TopUp, topUpId: Guid.NewGuid()),
            payment);
        await db.SaveChangesAsync();

        var walletService = new WalletService(new WalletRepository(db));
        WalletBalances balanceBefore = (await walletService.GetBalancesAsync(wallet.Id))!;
        IReadOnlyList<LedgerEntry> ledgerBefore = await new WalletRepository(db).GetEntriesAsync(wallet.Id);
        var billerCatalog = new BillerCatalog(
        [
            new Biller(
                billerId,
                "TEST-BILLER",
                "Test Biller",
                true,
                [
                    new BillerService(
                        serviceId,
                        "TEST-SERVICE",
                        "Test service",
                        Money.Of(1m),
                        Money.Of(1000m),
                        true,
                        [])
                ])
        ]);
        var service = new ReconciliationService(
            new EfReconciliationRepository(db),
            new EfPaymentReconciliationPort(db, billerCatalog),
            TimeProvider.System,
            NullLogger<ReconciliationService>.Instance);
        const string csv =
            "reference,amount,status,date\n" +
            "HARD-CASE-7,350.00,Completed,2026-03-20";
        var input = new SettlementFileInput(billerId, "settlement.csv", csv, new DateOnly(2026, 3, 20));

        ReconciliationResult first = await service.ReconcileAsync(input);
        ReconciliationResult duplicate = await service.ReconcileAsync(input);

        Assert.True(first.Succeeded);
        Assert.False(first.IsDuplicate);
        Assert.Equal(ReconciliationMatchStatus.FailedInPayLink, Assert.Single(first.Items).MatchStatus);
        Assert.True(Assert.Single(first.Items).RequiresSupportReview);
        Assert.True(duplicate.Succeeded);
        Assert.True(duplicate.IsDuplicate);
        Assert.Equal(first.Run!.Id, duplicate.Run!.Id);

        Payment storedPayment = await db.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == payment.Id);
        Assert.Equal(PaymentStatus.Failed, storedPayment.Status);

        WalletBalances balanceAfter = (await walletService.GetBalancesAsync(wallet.Id))!;
        IReadOnlyList<LedgerEntry> ledgerAfter = await new WalletRepository(db).GetEntriesAsync(wallet.Id);
        Assert.Equal(balanceBefore, balanceAfter);
        Assert.Equal(ledgerBefore.Select(entry => entry.Id), ledgerAfter.Select(entry => entry.Id));
        Assert.Equal(ledgerBefore.Select(entry => entry.Amount), ledgerAfter.Select(entry => entry.Amount));

        ReconciliationRun? persistedRun = await new EfReconciliationRepository(db).FindRunByIdAsync(first.Run.Id);
        Assert.NotNull(persistedRun);
        Assert.Single(await new EfReconciliationRepository(db).GetItemsByRunAsync(first.Run.Id));
    }
}