using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public class PaymentRecoveryPersistenceTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecoveryAfterReload_ContinuesFromPersistedAttemptsAndNextDueTime()
    {
        SeededPayment seeded = await SeedUnknownPaymentAsync(Start);
        var clock = new FakeTimeProvider(Start.AddMinutes(1));

        await using (var firstDb = postgres.CreateDbContext())
        {
            var adapter = new FakeRecoveryAdapter();
            adapter.QueueResponse(BillerPaymentStatus.Unknown);
            var service = CreateService(
                new EfPaymentStore(firstDb),
                clock,
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                new RecordingRecoveryWalletOperations());

            PaymentRecoveryOutcome first = await service.RecoverPaymentAsync(seeded.PaymentId);
            Assert.Equal(PaymentRecoveryOutcomeKind.RemainedUnknown, first.Kind);
        }

        await using (var reloadDb = postgres.CreateDbContext())
        {
            Payment reloaded = await reloadDb.Set<Payment>()
                .AsNoTracking()
                .SingleAsync(payment => payment.Id == seeded.PaymentId);

            Assert.Equal(PaymentStatus.Unknown, reloaded.Status);
            Assert.Equal(1, reloaded.RecoveryAttempts);
            Assert.Equal(Start, reloaded.UnknownAt);
            Assert.Equal(Start.AddMinutes(5), reloaded.NextRecoveryAt);
            Assert.Null(reloaded.RecoveryClaimToken);

            Hold hold = await reloadDb.Set<Hold>()
                .AsNoTracking()
                .SingleAsync(item => item.PaymentId == seeded.PaymentId);
            Assert.Equal(HoldStatus.Held, hold.Status);
        }

        // Before the persisted due time, no query happens.
        await using (var earlyDb = postgres.CreateDbContext())
        {
            var adapter = new FakeRecoveryAdapter();
            var service = CreateService(
                new EfPaymentStore(earlyDb),
                new FakeTimeProvider(Start.AddMinutes(4)),
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                new RecordingRecoveryWalletOperations());

            Assert.Equal(0, await service.RecoverDuePaymentsAsync());
            Assert.Equal(0, adapter.StatusCalls);
        }

        // At the persisted due time the query runs and uses the second offset.
        clock.Advance(TimeSpan.FromMinutes(4));
        await using (var dueDb = postgres.CreateDbContext())
        {
            var adapter = new FakeRecoveryAdapter();
            adapter.QueueResponse(BillerPaymentStatus.Accepted);
            var service = CreateService(
                new EfPaymentStore(dueDb),
                clock,
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                new RecordingRecoveryWalletOperations());

            Assert.Equal(1, await service.RecoverDuePaymentsAsync());
            Assert.Equal(1, adapter.StatusCalls);
        }

        await using var verifyDb = postgres.CreateDbContext();
        Payment stored = await verifyDb.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(payment => payment.Id == seeded.PaymentId);
        Assert.Equal(2, stored.RecoveryAttempts);
        Assert.Equal(Start.AddMinutes(15), stored.NextRecoveryAt);
    }

    [Fact]
    public async Task ConcurrentWorkers_OnlyOneClaimsAndQueriesThePayment()
    {
        SeededPayment seeded = await SeedUnknownPaymentAsync(Start);
        var clock = new FakeTimeProvider(Start.AddMinutes(1));
        var adapter = new FakeRecoveryAdapter();
        var statusEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        adapter.OnGetStatus = async (_, cancellationToken) =>
        {
            statusEntered.TrySetResult();
            await releaseStatus.Task.WaitAsync(cancellationToken);
            return new BillerPaymentResult(BillerPaymentStatus.Succeeded, "REF-1", null);
        };
        var wallet = new RecordingRecoveryWalletOperations();

        await using var dbA = postgres.CreateDbContext();
        await using var dbB = postgres.CreateDbContext();
        var serviceA = CreateService(
            new EfPaymentStore(dbA),
            clock,
            new FakeRecoveryCatalog(seeded.BillerServiceId),
            new RecordingRecoveryAdapterFactory(adapter),
            wallet,
            workerId: "worker-a");
        var serviceB = CreateService(
            new EfPaymentStore(dbB),
            clock,
            new FakeRecoveryCatalog(seeded.BillerServiceId),
            new RecordingRecoveryAdapterFactory(adapter),
            wallet,
            workerId: "worker-b");

        Task<PaymentRecoveryOutcome> firstTask = serviceA.RecoverPaymentAsync(seeded.PaymentId);
        await statusEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The claim lease is active even though NextRecoveryAt is already due.
        PaymentRecoveryOutcome second = await serviceB.RecoverPaymentAsync(seeded.PaymentId);
        Assert.Equal(PaymentRecoveryOutcomeKind.NotClaimed, second.Kind);
        Assert.Equal(1, adapter.StatusCalls);
        Assert.Empty(await new EfPaymentStore(dbB).FindDueRecoveryIdsAsync(clock.GetUtcNow(), 10));

        releaseStatus.TrySetResult();
        PaymentRecoveryOutcome first = await firstTask;

        Assert.Equal(PaymentRecoveryOutcomeKind.Completed, first.Kind);
        Assert.Equal(1, adapter.StatusCalls);
        Assert.Equal(1, wallet.CompleteCalls);
        Assert.Equal(0, wallet.ReleaseCalls);

        await using var verifyDb = postgres.CreateDbContext();
        Payment stored = await verifyDb.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(payment => payment.Id == seeded.PaymentId);
        Assert.Equal(PaymentStatus.Completed, stored.Status);
        Assert.Null(stored.RecoveryClaimToken);
    }

    [Fact]
    public async Task StaleClaim_TakeoverIsSafeAndOldWorkerCannotUpdatePaymentOrWallet()
    {
        SeededPayment seeded = await SeedUnknownPaymentAsync(Start);
        var clock = new FakeTimeProvider(Start.AddMinutes(1));
        var adapter = new FakeRecoveryAdapter();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        adapter.OnGetStatus = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref call) == 1)
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken);
            }

            return new BillerPaymentResult(BillerPaymentStatus.Succeeded, "REF-1", null);
        };
        var wallet = new RecordingRecoveryWalletOperations();
        var events = new RecordingRecoveryEventPublisher();

        var services = new ServiceCollection();
        services.AddScoped(_ => postgres.CreateDbContext());
        services.AddScoped<EfPaymentStore>();
        services.AddScoped<IPaymentRecoveryStore>(sp => sp.GetRequiredService<EfPaymentStore>());
        await using var provider = services.BuildServiceProvider();
        await using var scopeA = provider.CreateAsyncScope();
        await using var scopeB = provider.CreateAsyncScope();

        var serviceA = CreateService(
            scopeA.ServiceProvider.GetRequiredService<IPaymentRecoveryStore>(),
            clock,
            new FakeRecoveryCatalog(seeded.BillerServiceId),
            new RecordingRecoveryAdapterFactory(adapter),
            wallet,
            leaseDuration: TimeSpan.FromSeconds(15),
            billerTimeout: TimeSpan.FromSeconds(10),
            workerId: "worker-a",
            eventPublisher: events);
        var serviceB = CreateService(
            scopeB.ServiceProvider.GetRequiredService<IPaymentRecoveryStore>(),
            clock,
            new FakeRecoveryCatalog(seeded.BillerServiceId),
            new RecordingRecoveryAdapterFactory(adapter),
            wallet,
            leaseDuration: TimeSpan.FromSeconds(15),
            billerTimeout: TimeSpan.FromSeconds(10),
            workerId: "worker-b",
            eventPublisher: events);

        Task<PaymentRecoveryOutcome> firstTask = serviceA.RecoverPaymentAsync(seeded.PaymentId);
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // While the lease is valid, no takeover is possible. The lease is 15
        // seconds, so stop one second before it expires.
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal(
            PaymentRecoveryOutcomeKind.NotClaimed,
            (await serviceB.RecoverPaymentAsync(seeded.PaymentId)).Kind);
        Assert.Equal(1, adapter.StatusCalls);

        // After lease expiry another worker owns the payment and resolves it.
        clock.Advance(TimeSpan.FromSeconds(2));
        PaymentRecoveryOutcome second = await serviceB.RecoverPaymentAsync(seeded.PaymentId);
        Assert.Equal(PaymentRecoveryOutcomeKind.Completed, second.Kind);
        Assert.Equal(2, adapter.StatusCalls);
        Assert.Equal(1, wallet.CompleteCalls);
        Assert.Single(events.Events);

        // The old worker now returns from the biller, but it no longer owns the
        // claim and must not change the payment, call the wallet or publish events.
        releaseFirst.TrySetResult();
        PaymentRecoveryOutcome first = await firstTask;
        Assert.Equal(PaymentRecoveryOutcomeKind.OwnershipLost, first.Kind);
        Assert.Equal(1, wallet.CompleteCalls);
        Assert.Equal(0, wallet.ReleaseCalls);
        Assert.Single(events.Events);

        await using var verifyDb = postgres.CreateDbContext();
        Payment stored = await verifyDb.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(payment => payment.Id == seeded.PaymentId);
        Assert.Equal(PaymentStatus.Completed, stored.Status);
        var completedEvent = Assert.IsType<PaymentCompletedIntegrationEvent>(
            Assert.Single(events.Events));
        Assert.Equal(seeded.PaymentId, completedEvent.PaymentId);
    }

    [Fact]
    public async Task ConfirmedFailure_WalletReleaseFailure_LeavesFailedThenLaterRecoveryRefundsWithoutRequery()
    {
        SeededPayment seeded = await SeedUnknownPaymentAsync(Start);
        var clock = new FakeTimeProvider(Start.AddMinutes(1));
        var adapter = new FakeRecoveryAdapter();
        adapter.QueueResponse(BillerPaymentStatus.Refused, "biller refused");

        await using (var firstDb = postgres.CreateDbContext())
        {
            var wallet = new FailOnceWalletOperations(
                new WalletService(new WalletRepository(firstDb), new EfAuditLogger(firstDb)));
            var service = CreateService(
                new EfPaymentStore(firstDb),
                clock,
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                wallet,
                workerId: "worker-1");

            PaymentRecoveryOutcome first = await service.RecoverPaymentAsync(seeded.PaymentId);

            Assert.Equal(PaymentRecoveryOutcomeKind.RefundPending, first.Kind);
            Assert.Equal(1, adapter.StatusCalls);
            Assert.Equal(1, wallet.ReleaseCalls);
            Assert.Equal(0, wallet.SuccessfulReleases);
        }

        await using (var verifyFailedDb = postgres.CreateDbContext())
        {
            Payment stored = await verifyFailedDb.Set<Payment>()
                .AsNoTracking()
                .SingleAsync(payment => payment.Id == seeded.PaymentId);
            Assert.Equal(PaymentStatus.Failed, stored.Status);
            Assert.NotNull(stored.NextRecoveryAt);
            Assert.Null(stored.RecoveryClaimToken);

            Hold hold = await verifyFailedDb.Set<Hold>()
                .AsNoTracking()
                .SingleAsync(item => item.PaymentId == seeded.PaymentId);
            Assert.Equal(HoldStatus.Held, hold.Status);
        }

        // Before the persisted refund retry time, nothing runs.
        clock.Advance(TimeSpan.FromSeconds(59));
        await using (var earlyDb = postgres.CreateDbContext())
        {
            var wallet = new FailOnceWalletOperations(
                new WalletService(new WalletRepository(earlyDb), new EfAuditLogger(earlyDb)))
            {
                FailNextRelease = false
            };
            var service = CreateService(
                new EfPaymentStore(earlyDb),
                clock,
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                wallet,
                workerId: "worker-2");

            Assert.Equal(0, await service.RecoverDuePaymentsAsync());
            Assert.Equal(1, adapter.StatusCalls);
        }

        // Later recovery releases the hold without querying the biller again.
        clock.Advance(TimeSpan.FromSeconds(1));
        await using (var secondDb = postgres.CreateDbContext())
        {
            var wallet = new FailOnceWalletOperations(
                new WalletService(new WalletRepository(secondDb), new EfAuditLogger(secondDb)))
            {
                FailNextRelease = false
            };
            var service = CreateService(
                new EfPaymentStore(secondDb),
                clock,
                new FakeRecoveryCatalog(seeded.BillerServiceId),
                new RecordingRecoveryAdapterFactory(adapter),
                wallet,
                workerId: "worker-2");

            Assert.Equal(1, await service.RecoverDuePaymentsAsync());
            Assert.Equal(1, adapter.StatusCalls);
            Assert.Equal(1, wallet.SuccessfulReleases);
        }

        await using var finalDb = postgres.CreateDbContext();
        Payment refunded = await finalDb.Set<Payment>()
            .AsNoTracking()
            .SingleAsync(payment => payment.Id == seeded.PaymentId);
        Assert.Equal(PaymentStatus.Refunded, refunded.Status);
        Assert.Null(refunded.NextRecoveryAt);

        Hold releasedHold = await finalDb.Set<Hold>()
            .AsNoTracking()
            .SingleAsync(item => item.PaymentId == seeded.PaymentId);
        Assert.Equal(HoldStatus.Released, releasedHold.Status);

        List<LedgerEntry> releaseEntries = await finalDb.Set<LedgerEntry>()
            .Where(entry => entry.PaymentId == seeded.PaymentId &&
                            entry.EntryType == LedgerEntryType.Release)
            .ToListAsync();
        Assert.Single(releaseEntries);
    }

    private async Task<SeededPayment> SeedUnknownPaymentAsync(DateTimeOffset unknownAt)
    {
        (Account account, Wallet wallet) = WalletBalanceTests.NewAccountWithWallet();
        var payment = new Payment(
            Guid.NewGuid(),
            account.Id,
            null,
            Guid.NewGuid(),
            Money.Of(100m),
            Money.Zero,
            Money.Of(100m),
            unknownAt.AddMinutes(-10));

        payment.TransitionTo(PaymentStatus.FundsHeld, failureReason: null, now: unknownAt.AddMinutes(-5));
        payment.TransitionTo(PaymentStatus.SentToBiller, failureReason: null, now: unknownAt.AddMinutes(-4));
        payment.TransitionTo(PaymentStatus.Unknown, failureReason: null, now: unknownAt);

        var hold = new Hold(wallet.Id, payment.Id, Money.Of(100m), unknownAt);

        await using (var seedDb = postgres.CreateDbContext())
        {
            seedDb.AddRange(
                account,
                wallet,
                payment,
                hold,
                WalletBalanceTests.Entry(wallet.Id, 500m, LedgerEntryType.TopUp),
                WalletBalanceTests.Entry(
                    wallet.Id,
                    100m,
                    LedgerEntryType.Hold,
                    paymentId: payment.Id));
            await seedDb.SaveChangesAsync();
        }

        return new SeededPayment(payment.Id, payment.BillerServiceId);
    }

    private static PaymentRecoveryService CreateService(
        IPaymentRecoveryStore store,
        TimeProvider timeProvider,
        IBillerCatalog catalog,
        IBillerAdapterFactory adapterFactory,
        IWalletOperations walletOperations,
        TimeSpan? leaseDuration = null,
        TimeSpan? billerTimeout = null,
        string? workerId = null,
        IEventPublisher? eventPublisher = null,
        int maxReleaseAttempts = 5) =>
        new(
            store,
            catalog,
            adapterFactory,
            walletOperations,
            new FakeRecoveryFeeCalculation(),
            timeProvider,
            new PaymentProcessingOptions
            {
                BillerTimeout = billerTimeout ?? TimeSpan.FromSeconds(10)
            },
            new PaymentRecoveryOptions
            {
                LeaseDuration = leaseDuration ?? TimeSpan.FromMinutes(2),
                MaxReleaseAttempts = maxReleaseAttempts
            },
            eventPublisher: eventPublisher,
            workerId: workerId);

    private sealed class FakeRecoveryFeeCalculation : IFeeCalculation
    {
        public Money CalculateFee(Guid billerServiceId, Money amount) => Money.Zero;

        public Money CalculateAgentCommission(Money fee) => fee * 0.4m;
    }

    private sealed class RecordingRecoveryEventPublisher : IEventPublisher
    {
        private readonly List<object> _events = [];

        public IReadOnlyList<object> Events
        {
            get
            {
                lock (_events)
                {
                    return _events.ToList();
                }
            }
        }

        public Task PublishAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : class
        {
            lock (_events)
            {
                _events.Add(domainEvent);
            }

            return Task.CompletedTask;
        }
    }

    private sealed record SeededPayment(Guid PaymentId, Guid BillerServiceId);

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeRecoveryCatalog(Guid serviceId) : IBillerCatalog
    {
        public Task<BillerServiceInfo?> FindServiceAsync(
            Guid billerServiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                billerServiceId == serviceId
                    ? new BillerServiceInfo(
                        serviceId,
                        "ELECTROCO",
                        "ELEC-1",
                        true,
                        Money.Of(5m),
                        Money.Of(10_000m))
                    : null);
    }

    private sealed class RecordingRecoveryAdapterFactory(IBillerAdapter adapter) : IBillerAdapterFactory
    {
        public IBillerAdapter Create(string billerCode) =>
            string.Equals(billerCode, adapter.BillerCode, StringComparison.OrdinalIgnoreCase)
                ? adapter
                : throw new InvalidOperationException(
                    $"No adapter is registered for biller '{billerCode}'.");
    }

    private sealed class FakeRecoveryAdapter : IBillerAdapter
    {
        private readonly Queue<BillerPaymentResult> _responses = new();
        private int _statusCalls;

        public string BillerCode => "ELECTROCO";
        public int StatusCalls => Volatile.Read(ref _statusCalls);
        public Func<string, CancellationToken, Task<BillerPaymentResult>>? OnGetStatus { get; set; }

        public void QueueResponse(BillerPaymentStatus status, string? reason = null) =>
            _responses.Enqueue(new BillerPaymentResult(status, null, reason));

        public Task<BillInquiryResult> InquireAsync(
            BillInquiryRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<BillerPaymentResult> GetStatusAsync(
            string paymentReference,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _statusCalls);

            if (OnGetStatus is not null)
            {
                return await OnGetStatus(paymentReference, cancellationToken);
            }

            lock (_responses)
            {
                if (_responses.Count > 0)
                {
                    return _responses.Dequeue();
                }
            }

            return new BillerPaymentResult(BillerPaymentStatus.Unknown, null, "no response configured");
        }
    }

    private sealed class RecordingRecoveryWalletOperations : IWalletOperations
    {
        private int _completeCalls;
        private int _successfulCompletions;
        private int _releaseCalls;
        private int _successfulReleases;

        public int CompleteCalls => Volatile.Read(ref _completeCalls);
        public int SuccessfulCompletions => Volatile.Read(ref _successfulCompletions);
        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);
        public int SuccessfulReleases => Volatile.Read(ref _successfulReleases);

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            throw new NotSupportedException();

        public Task<WalletResult> PlaceHoldAsync(
            Guid walletId,
            Guid paymentId,
            Money total) =>
            throw new NotSupportedException();

        public Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        {
            Interlocked.Increment(ref _releaseCalls);
            Interlocked.Increment(ref _successfulReleases);
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId)
        {
            Interlocked.Increment(ref _completeCalls);
            Interlocked.Increment(ref _successfulCompletions);
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> TopUpAsync(
            Guid topUpId,
            Guid walletId,
            Money amount,
            TopUpMethod method,
            Guid? agentId,
            string? reference) =>
            throw new NotSupportedException();
    }

    private sealed class FailOnceWalletOperations(IWalletOperations inner) : IWalletOperations
    {
        private int _releaseCalls;
        private int _successfulReleases;

        public bool FailNextRelease { get; init; } = true;
        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);
        public int SuccessfulReleases => Volatile.Read(ref _successfulReleases);

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            inner.GetBalancesAsync(walletId);

        public Task<WalletResult> PlaceHoldAsync(
            Guid walletId,
            Guid paymentId,
            Money total) =>
            inner.PlaceHoldAsync(walletId, paymentId, total);

        public async Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        {
            Interlocked.Increment(ref _releaseCalls);

            if (FailNextRelease && Volatile.Read(ref _successfulReleases) == 0)
            {
                await Task.CompletedTask;
                return WalletResult.Failed(WalletFailure.ConcurrentUpdate);
            }

            WalletResult result = await inner.ReleaseHoldAsync(paymentId);
            if (result.Succeeded)
            {
                Interlocked.Increment(ref _successfulReleases);
            }

            return result;
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId) =>
            inner.CompleteHoldAsync(paymentId, billAmount, fee, commission, agentId);

        public Task<WalletResult> TopUpAsync(
            Guid topUpId,
            Guid walletId,
            Money amount,
            TopUpMethod method,
            Guid? agentId,
            string? reference) =>
            inner.TopUpAsync(topUpId, walletId, amount, method, agentId, reference);
    }
}