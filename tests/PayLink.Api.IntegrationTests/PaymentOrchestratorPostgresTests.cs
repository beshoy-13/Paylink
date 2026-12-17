using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Api.IntegrationTests;

[Collection("PaymentIntegration")]
public class PaymentOrchestratorPostgresTests(PaymentIntegrationFixture fixture)
{
    [Fact]
    public async Task ConcurrentDuplicateRequests_CreateOnePaymentOneHold_AndOneBillerCall()
    {
        await fixture.SeedSystemWalletAsync();
        var seeded = await fixture.SeedFundedCustomerWalletAsync(500m);
        var serviceId = Guid.NewGuid();
        var adapter = new ControllableBillerAdapter(BillerPaymentStatus.Succeeded, reference: "REF-OK-1", waitForRelease: true);

        await using var provider = fixture.CreateProvider(options =>
        {
            options.UseFakeCatalog(PaymentIntegrationFakes.CatalogFor(serviceId));
            options.UseFakeFraudAssessment(PaymentIntegrationFakes.AllowFraud());
            options.UseFakeWalletLocator(PaymentIntegrationFakes.WalletLocatorFor(seeded.AccountId, seeded.WalletId));
            options.UseFakeBillerAdapterFactory(new ControllableBillerAdapterFactory(adapter));
            options.UseFakeFeeCalculation(PaymentIntegrationFakes.FixedFee(2.50m));
        });

        var command = new PaymentCommand(
            seeded.AccountId,
            "idem-concurrent-1",
            serviceId,
            Money.Of(100m),
            Fields: new Dictionary<string, string> { ["meter"] = "12345" });

        await using var scopeA = provider.CreateAsyncScope();
        var orchestratorA = scopeA.ServiceProvider.GetRequiredService<PaymentOrchestrator>();
        var requestATask = orchestratorA.PayAsync(command);

        PaymentOutcome outcomeA;
        var completedNormally = false;

        try
        {
            // Wait for either A to finish or the biller to signal that A reached it.
            // Watching A as well means a failure before the biller is surfaced with
            // its original exception instead of a misleading gate timeout.
            var first = await Task.WhenAny(requestATask, adapter.Started.Task)
                .WaitAsync(TimeSpan.FromSeconds(10));

            if (first == requestATask)
            {
                // A finished first: await it so its real exception propagates, and
                // make an unexpected early success an explicit test failure.
                outcomeA = await requestATask;
                throw new InvalidOperationException(
                    $"Request A finished before reaching the biller ({outcomeA.Kind}/{outcomeA.Status}); " +
                    "the in-flight duplicate scenario cannot be exercised.");
            }

            PaymentOutcome outcomeB;
            await using (var scopeB = provider.CreateAsyncScope())
            {
                var orchestratorB = scopeB.ServiceProvider.GetRequiredService<PaymentOrchestrator>();
                outcomeB = await orchestratorB.PayAsync(command);
            }

            // B should see in-progress replay while A is blocked in biller.
            Assert.Equal(PaymentOutcomeKind.InProgress, outcomeB.Kind);
            // Status is the claimed payment's current persisted status at replay time.
            // A has already moved to SentToBiller before calling the biller.
            Assert.Equal(PaymentStatus.SentToBiller, outcomeB.Status);
            Assert.NotNull(outcomeB.PaymentId);

            adapter.Release.TrySetResult();
            outcomeA = await requestATask;

            Assert.Equal(PaymentOutcomeKind.Completed, outcomeA.Kind);
            Assert.Equal(PaymentStatus.Completed, outcomeA.Status);
            Assert.Equal(outcomeA.PaymentId, outcomeB.PaymentId);
            Assert.Equal(1, adapter.PayCalls);

            await using var db = fixture.CreateDbContext();
            var payments = await db.Set<Payment>().Where(p => p.AccountId == seeded.AccountId).ToListAsync();
            var payment = Assert.Single(payments);
            Assert.Equal(outcomeA.PaymentId, payment.Id);
            Assert.Equal(PaymentStatus.Completed, payment.Status);

            var idempotency = await db.Set<PaymentIdempotency>()
                .Where(x => x.AccountId == seeded.AccountId && x.Key == "idem-concurrent-1")
                .ToListAsync();
            var idem = Assert.Single(idempotency);
            Assert.Equal(payment.Id, idem.PaymentId);
            Assert.Equal(PaymentIdempotencyStatus.Completed, idem.Status);

            var holdRows = await db.Database.SqlQueryRaw<HoldRow>("""
                SELECT "PaymentId" AS "PaymentId", "Status" AS "Status", "Amount" AS "Amount"
                FROM holds
                WHERE "PaymentId" = {0}
                """, payment.Id).ToListAsync();
            var hold = Assert.Single(holdRows);
            Assert.Equal("Completed", hold.Status);
            Assert.Equal(102.50m, hold.Amount);

            var entries = await db.Set<LedgerEntry>()
                .Where(e => e.PaymentId == payment.Id)
                .ToListAsync();

            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Hold);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.FinalCharge);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.FeeIncome);
            Assert.DoesNotContain(entries, e => e.EntryType == LedgerEntryType.Release);

            // Wallet balances reflect completed payment (100 + 2.50 charged).
            await using var verifyScope = provider.CreateAsyncScope();
            var walletOps = verifyScope.ServiceProvider.GetRequiredService<IWalletOperations>();
            var balances = await walletOps.GetBalancesAsync(seeded.WalletId);
            Assert.NotNull(balances);
            Assert.Equal(Money.Of(397.50m), balances!.AvailableBalance);
            Assert.Equal(Money.Zero, balances.HeldBalance);

            // System wallet got fee income (seeded by migration). We verify by entry presence above.
            completedNormally = true;
        }
        finally
        {
            // A failed assertion must not leave A blocked on the gate while its
            // scoped DbContext is disposed.
            adapter.Release.TrySetResult();

            if (!completedNormally)
            {
                try
                {
                    // Keep scope A alive until its work really finishes.
                    await requestATask;
                }
                catch
                {
                    // Preserve the primary failure; A's exception was already
                    // surfaced above if A was the task that finished first.
                }
            }
        }
    }

    [Fact]
    public async Task SimultaneousDuplicateRequests_CreateOnePaymentOneHold_AndOneBillerCall()
    {
        await fixture.SeedSystemWalletAsync();
        var seeded = await fixture.SeedFundedCustomerWalletAsync(500m);
        var serviceId = Guid.NewGuid();
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-SIMULTANEOUS-1",
            waitForRelease: true);

        await using var provider = fixture.CreateProvider(options =>
        {
            options.UseFakeCatalog(PaymentIntegrationFakes.CatalogFor(serviceId));
            options.UseFakeFraudAssessment(PaymentIntegrationFakes.AllowFraud());
            options.UseFakeWalletLocator(PaymentIntegrationFakes.WalletLocatorFor(seeded.AccountId, seeded.WalletId));
            options.UseFakeBillerAdapterFactory(new ControllableBillerAdapterFactory(adapter));
            options.UseFakeFeeCalculation(PaymentIntegrationFakes.FixedFee(2.50m));
        });

        const int requestCount = 5;
        var command = new PaymentCommand(
            seeded.AccountId,
            "idem-simultaneous-1",
            serviceId,
            Money.Of(100m),
            Fields: new Dictionary<string, string> { ["meter"] = "12345" });

        // One scope per request means one DbContext, one pair of EF stores and one
        // WalletService per request. The start barrier releases them together.
        var scopes = Enumerable.Range(0, requestCount)
            .Select(_ => provider.CreateAsyncScope())
            .ToArray();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replaysDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishedCount = 0;

        try
        {
            var requests = scopes.Select(async scope =>
            {
                await start.Task;
                return await scope.ServiceProvider
                    .GetRequiredService<PaymentOrchestrator>()
                    .PayAsync(command);
            }).ToArray();

            // Only the winning claimant reaches the biller. The other four finish
            // by replaying the claimed row, so four completions is a deterministic
            // signal that every duplicate has settled its idempotency claim.
            foreach (var request in requests)
            {
                _ = request.ContinueWith(_ =>
                {
                    if (Interlocked.Increment(ref finishedCount) == requestCount - 1)
                        replaysDone.TrySetResult();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            start.TrySetResult();
            await replaysDone.Task.WaitAsync(TimeSpan.FromSeconds(30));

            // Now the duplicates have been handled; let the single biller call finish.
            adapter.Release.TrySetResult();
            var outcomes = await Task.WhenAll(requests);

            Assert.All(outcomes, outcome => Assert.NotNull(outcome.PaymentId));
            var paymentId = outcomes[0].PaymentId!.Value;
            Assert.All(outcomes, outcome => Assert.Equal(paymentId, outcome.PaymentId));
            Assert.Equal(1, adapter.PayCalls);

            await using var db = fixture.CreateDbContext();
            var payments = await db.Set<Payment>()
                .Where(p => p.AccountId == seeded.AccountId)
                .ToListAsync();
            var payment = Assert.Single(payments);
            Assert.Equal(paymentId, payment.Id);
            Assert.Equal(PaymentStatus.Completed, payment.Status);

            var idempotency = await db.Set<PaymentIdempotency>()
                .Where(x => x.AccountId == seeded.AccountId && x.Key == "idem-simultaneous-1")
                .ToListAsync();
            var idem = Assert.Single(idempotency);
            Assert.Equal(payment.Id, idem.PaymentId);
            Assert.Equal(PaymentIdempotencyStatus.Completed, idem.Status);

            var hold = Assert.Single(await db.Database.SqlQueryRaw<HoldRow>("""
                SELECT "PaymentId" AS "PaymentId", "Status" AS "Status", "Amount" AS "Amount"
                FROM holds WHERE "PaymentId" = {0}
                """, payment.Id).ToListAsync());
            Assert.Equal("Completed", hold.Status);
            Assert.Equal(102.50m, hold.Amount);

            var entries = await db.Set<LedgerEntry>()
                .Where(e => e.PaymentId == payment.Id)
                .ToListAsync();

            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Hold);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.FinalCharge);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.FeeIncome);
            Assert.DoesNotContain(entries, e => e.EntryType == LedgerEntryType.Release);

            await using var verifyScope = provider.CreateAsyncScope();
            var walletOps = verifyScope.ServiceProvider.GetRequiredService<IWalletOperations>();
            var balances = await walletOps.GetBalancesAsync(seeded.WalletId);
            Assert.NotNull(balances);
            Assert.Equal(Money.Of(397.50m), balances!.AvailableBalance);
            Assert.Equal(Money.Zero, balances.HeldBalance);
        }
        finally
        {
            // Release every possible waiter before scopes/DbContexts are disposed.
            start.TrySetResult();
            adapter.Release.TrySetResult();
            foreach (var scope in scopes)
                await scope.DisposeAsync();
        }
    }

    [Fact]
    public async Task BillerTimeout_MarksPaymentUnknown_AndKeepsHoldReserved()
    {
        var seeded = await fixture.SeedFundedCustomerWalletAsync(300m);
        var serviceId = Guid.NewGuid();

        // Test-specific timing: the biller respects the supplied token and outlives
        // this short timeout, so the real orchestrator takes its Unknown path fast.
        var testTimeout = TimeSpan.FromMilliseconds(250);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            delay: TimeSpan.FromSeconds(1),
            reason: "should-timeout");

        await using var provider = fixture.CreateProvider(options =>
        {
            options.BillerTimeout = testTimeout;
            options.UseFakeCatalog(PaymentIntegrationFakes.CatalogFor(serviceId));
            options.UseFakeFraudAssessment(PaymentIntegrationFakes.AllowFraud());
            options.UseFakeWalletLocator(PaymentIntegrationFakes.WalletLocatorFor(seeded.AccountId, seeded.WalletId));
            options.UseFakeBillerAdapterFactory(new ControllableBillerAdapterFactory(adapter));
            options.UseFakeFeeCalculation(PaymentIntegrationFakes.FixedFee(2.50m));
        });

        // The override belongs to this test provider only; the production default is unchanged.
        Assert.Equal(testTimeout, provider.GetRequiredService<PaymentProcessingOptions>().BillerTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), new PaymentProcessingOptions().BillerTimeout);

        var command = new PaymentCommand(seeded.AccountId, "idem-timeout-1", serviceId, Money.Of(100m));

        PaymentOutcome outcome;
        await using (var scope = provider.CreateAsyncScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<PaymentOrchestrator>();
            outcome = await orchestrator.PayAsync(command);
        }

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Contains("in time", outcome.Reason);
        Assert.Equal(1, adapter.PayCalls);

        await using var db = fixture.CreateDbContext();
        var payment = await db.Set<Payment>().SingleAsync(p => p.Id == outcome.PaymentId);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);

        var hold = Assert.Single(await db.Database.SqlQueryRaw<HoldRow>("""
            SELECT "PaymentId" AS "PaymentId", "Status" AS "Status", "Amount" AS "Amount"
            FROM holds WHERE "PaymentId" = {0}
            """, payment.Id).ToListAsync());
        Assert.Equal("Held", hold.Status);
        Assert.Equal(102.50m, hold.Amount);

        var entries = await db.Set<LedgerEntry>().Where(e => e.PaymentId == payment.Id).ToListAsync();
        Assert.Single(entries, e => e.EntryType == LedgerEntryType.Hold);
        Assert.DoesNotContain(entries, e => e.EntryType == LedgerEntryType.Release);
        Assert.DoesNotContain(entries, e => e.EntryType == LedgerEntryType.FinalCharge);

        await using (var verifyScope = provider.CreateAsyncScope())
        {
            var balances = await verifyScope.ServiceProvider.GetRequiredService<IWalletOperations>().GetBalancesAsync(seeded.WalletId);
            Assert.NotNull(balances);
            Assert.Equal(Money.Of(197.50m), balances!.AvailableBalance); // reserved
            Assert.Equal(Money.Of(102.50m), balances.HeldBalance);
        }

        // Replay is safe and does not call biller again.
        PaymentOutcome replay;
        await using (var replayScope = provider.CreateAsyncScope())
        {
            replay = await replayScope.ServiceProvider.GetRequiredService<PaymentOrchestrator>().PayAsync(command);
        }

        Assert.Equal(PaymentOutcomeKind.Unknown, replay.Kind);
        Assert.Equal(outcome.PaymentId, replay.PaymentId);
        Assert.Equal(1, adapter.PayCalls);

        await using var db2 = fixture.CreateDbContext();
        Assert.Equal(1, await db2.Set<Payment>().CountAsync(p => p.AccountId == seeded.AccountId && p.Id == outcome.PaymentId));
        Assert.Equal(1, await db2.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM holds WHERE \"PaymentId\" = {0}", outcome.PaymentId!).SingleAsync());
    }

    [Fact]
    public async Task ConfirmedBillerRefusal_ReleasesHoldOnce_AndReplayDoesNotRepeatRelease()
    {
        await fixture.SeedSystemWalletAsync();
        var seeded = await fixture.SeedFundedCustomerWalletAsync(300m);
        var serviceId = Guid.NewGuid();
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Refused,
            reason: "Invalid bill details");

        await using var provider = fixture.CreateProvider(options =>
        {
            options.UseFakeCatalog(PaymentIntegrationFakes.CatalogFor(serviceId));
            options.UseFakeFraudAssessment(PaymentIntegrationFakes.AllowFraud());
            options.UseFakeWalletLocator(PaymentIntegrationFakes.WalletLocatorFor(seeded.AccountId, seeded.WalletId));
            options.UseFakeBillerAdapterFactory(new ControllableBillerAdapterFactory(adapter));
            options.UseFakeFeeCalculation(PaymentIntegrationFakes.FixedFee(2.50m));
        });

        var command = new PaymentCommand(seeded.AccountId, "idem-refused-1", serviceId, Money.Of(100m));

        PaymentOutcome outcome;
        await using (var scope = provider.CreateAsyncScope())
        {
            outcome = await scope.ServiceProvider.GetRequiredService<PaymentOrchestrator>().PayAsync(command);
        }

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, outcome.Status);
        Assert.Equal("Invalid bill details", outcome.Reason);
        Assert.Equal(1, adapter.PayCalls);

        await using (var db = fixture.CreateDbContext())
        {
            var payment = await db.Set<Payment>().SingleAsync(p => p.Id == outcome.PaymentId);
            Assert.Equal(PaymentStatus.Refunded, payment.Status);
            Assert.Equal("Invalid bill details", payment.FailureReason);

            var hold = Assert.Single(await db.Database.SqlQueryRaw<HoldRow>("""
                SELECT "PaymentId" AS "PaymentId", "Status" AS "Status", "Amount" AS "Amount"
                FROM holds WHERE "PaymentId" = {0}
                """, payment.Id).ToListAsync());
            Assert.Equal("Released", hold.Status);

            var entries = await db.Set<LedgerEntry>().Where(e => e.PaymentId == payment.Id).ToListAsync();
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Hold);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Release);
            Assert.DoesNotContain(entries, e => e.EntryType == LedgerEntryType.FinalCharge);
        }

        await using (var verifyScope = provider.CreateAsyncScope())
        {
            var balances = await verifyScope.ServiceProvider.GetRequiredService<IWalletOperations>().GetBalancesAsync(seeded.WalletId);
            Assert.NotNull(balances);
            Assert.Equal(Money.Of(300m), balances!.AvailableBalance); // restored
            Assert.Equal(Money.Zero, balances.HeldBalance);
        }

        // Replay same request/key.
        PaymentOutcome replay;
        await using (var replayScope = provider.CreateAsyncScope())
        {
            replay = await replayScope.ServiceProvider.GetRequiredService<PaymentOrchestrator>().PayAsync(command);
        }

        Assert.Equal(PaymentOutcomeKind.Failed, replay.Kind);
        Assert.Equal(PaymentStatus.Refunded, replay.Status);
        Assert.Equal(outcome.PaymentId, replay.PaymentId);
        Assert.Equal(1, adapter.PayCalls);

        await using (var db2 = fixture.CreateDbContext())
        {
            Assert.Equal(1, await db2.Set<Payment>().CountAsync(p => p.AccountId == seeded.AccountId));
            Assert.Equal(1, await db2.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM holds WHERE \"PaymentId\" = {0}", outcome.PaymentId!).SingleAsync());

            var entries = await db2.Set<LedgerEntry>().Where(e => e.PaymentId == outcome.PaymentId).ToListAsync();
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Hold);
            Assert.Single(entries, e => e.EntryType == LedgerEntryType.Release); // no second release
        }
    }

    private sealed record HoldRow(Guid PaymentId, string Status, decimal Amount);
}

[CollectionDefinition("PaymentIntegration")]
public sealed class PaymentIntegrationCollection : ICollectionFixture<PaymentIntegrationFixture> { }