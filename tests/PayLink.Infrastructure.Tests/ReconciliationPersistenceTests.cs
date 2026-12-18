using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using PayLink.Accounts;
using PayLink.Catalog;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public sealed class ReconciliationPersistenceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task SuccessfulReconciliation_PersistsReportAndOutcomeAuditEvents()
    {
        await using var db = postgres.CreateDbContext();
        Guid paymentId = Guid.NewGuid();
        Guid accountId = Guid.NewGuid();
        var service = new ReconciliationService(
            new EfReconciliationRepository(db),
            new FixedPaymentReconciliationPort(
                new ReconcilablePayment(
                    paymentId,
                    accountId,
                    "AUDIT-REC-1",
                    Money.Of(350m),
                    ReconciliationPaymentStatus.Completed)),
            new PreservePaymentStatePort(),
            new EfAuditLogger(db),
            TimeProvider.System,
            NullLogger<ReconciliationService>.Instance);

        ReconciliationResult result = await service.ReconcileAsync(new SettlementFileInput(
            Guid.NewGuid(),
            "audit-reconciliation.csv",
            "AUDIT-REC-1,350.00,Completed,2026-03-20",
            new DateOnly(2026, 3, 20)));

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Run);
        List<AuditEvent> events = await db.Set<AuditEvent>()
            .AsNoTracking()
            .Where(auditEvent => auditEvent.EntityId == paymentId
                || auditEvent.EntityId == result.Run!.Id)
            .ToListAsync();

        var reportEvent = Assert.Single(events, auditEvent =>
            auditEvent.EventType == "ReconciliationReportProcessed");
        Assert.Equal("ReconciliationRun", reportEvent.EntityType);
        Assert.Contains(result.Run.Id.ToString(), reportEvent.Details);

        var paymentEvent = Assert.Single(events, auditEvent => auditEvent.EventType == "PaymentMatched");
        Assert.Equal("Payment", paymentEvent.EntityType);
        Assert.Equal(paymentId, paymentEvent.EntityId);
        Assert.Contains(result.Run.Id.ToString(), paymentEvent.Details);
        Assert.Contains("AUDIT-REC-1", paymentEvent.Details);
    }

    [Fact]
    public async Task InvalidSettlement_PersistsFailureAuditWithoutSuccessEvents()
    {
        await using var db = postgres.CreateDbContext();
        string fileName = $"invalid-{Guid.NewGuid():N}.csv";
        var service = new ReconciliationService(
            new EfReconciliationRepository(db),
            new FixedPaymentReconciliationPort(),
            new PreservePaymentStatePort(),
            new EfAuditLogger(db),
            TimeProvider.System,
            NullLogger<ReconciliationService>.Instance);

        ReconciliationResult result = await service.ReconcileAsync(new SettlementFileInput(
            Guid.NewGuid(),
            fileName,
            "not,valid",
            new DateOnly(2026, 3, 20)));

        Assert.False(result.Succeeded);
        List<AuditEvent> failedEvents = await db.Set<AuditEvent>()
            .AsNoTracking()
            .Where(auditEvent => auditEvent.EventType == "ReconciliationFailed")
            .ToListAsync();
        var failedEvent = Assert.Single(failedEvents, auditEvent =>
            auditEvent.Details?.Contains(fileName, StringComparison.Ordinal) == true);
        Assert.Equal("ReconciliationOperation", failedEvent.EntityType);
        Assert.DoesNotContain(
            await db.Set<AuditEvent>().AsNoTracking().ToListAsync(),
            auditEvent => auditEvent.Details?.Contains(fileName, StringComparison.Ordinal) == true
                && auditEvent.EventType != "ReconciliationFailed");
    }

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
            WalletBalanceTests.Entry(wallet.Id, 500m, LedgerEntryType.TopUp),
            payment);
        await db.SaveChangesAsync();

        var walletService = new WalletService(new WalletRepository(db), new EfAuditLogger(db));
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
            new PreservePaymentStatePort(),
            new EfAuditLogger(db),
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

    private sealed class PreservePaymentStatePort : IPaymentReconciliationStatePort
    {
        public Task<bool> TryResolveUnknownPaymentAsync(
            Guid paymentId,
            Guid reconciliationRunId,
            ReconciliationPaymentStatus resolvedStatus,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }

    private sealed class FixedPaymentReconciliationPort(params ReconcilablePayment[] payments)
        : IPaymentReconciliationPort
    {
        public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
            Guid billerId,
            DateOnly settlementDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReconcilablePayment>>(payments);
    }
}