using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Payments;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Payments.Tests;

public class PaymentRecoveryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecoverDue_ConfirmedSuccess_CompletesPaymentAndCompletesHoldOnce()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.QueueStatusResponse(BillerPaymentStatus.Succeeded);

        fixture.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(0, fixture.Adapter.StatusCalls);

        fixture.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, await fixture.Service.RecoverDuePaymentsAsync());

        Assert.Equal(PaymentStatus.Completed, payment.Status);
        Assert.Equal(1, fixture.Adapter.StatusCalls);
        Assert.Equal([payment.Id.ToString("N")], fixture.Adapter.StatusReferences);
        Assert.Equal(["ELECTROCO"], fixture.Factory.RequestedCodes);
        Assert.Equal(1, fixture.Wallet.CompleteCalls);
        Assert.Equal(1, fixture.Wallet.SuccessfulCompletions);
        Assert.Equal(0, fixture.Wallet.ReleaseCalls);

        // A resolved payment is never due again.
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(1, fixture.Adapter.StatusCalls);
        Assert.Equal(1, fixture.Wallet.CompleteCalls);
    }

    [Fact]
    public async Task RecoverDue_ConfirmedRefusal_TransitionsThroughFailedToRefundedAndReleasesOnce()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.QueueStatusResponse(BillerPaymentStatus.Refused, "biller refused");
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        Assert.Equal(PaymentRecoveryOutcomeKind.Refunded, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal("biller refused", payment.FailureReason);
        Assert.Equal(0, fixture.Wallet.CompleteCalls);
        Assert.Equal(1, fixture.Wallet.ReleaseCalls);
        Assert.Equal(1, fixture.Wallet.SuccessfulReleases);

        int failedSave = fixture.Store.SavedStatuses.ToList().IndexOf(PaymentStatus.Failed);
        int refundedSave = fixture.Store.SavedStatuses.ToList().IndexOf(PaymentStatus.Refunded);
        Assert.True(failedSave >= 0);
        Assert.True(refundedSave > failedSave);
    }

    [Fact]
    public async Task RecoverDue_NotFound_RemainsUnknownAndKeepsHold()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.QueueStatusResponse(BillerPaymentStatus.NotFound, "payment not found");
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        await AssertInconclusiveAsync(fixture, payment, outcome);
    }

    [Fact]
    public async Task RecoverDue_StillProcessing_RemainsUnknownAndKeepsHold()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.QueueStatusResponse(BillerPaymentStatus.Accepted, "still processing");
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        await AssertInconclusiveAsync(fixture, payment, outcome);
    }

    [Fact]
    public async Task RecoverDue_BillerTimeout_RemainsUnknownAndKeepsHold()
    {
        var fixture = new Fixture(billerTimeout: TimeSpan.FromMilliseconds(50));
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.OnGetStatus = async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new BillerPaymentResult(BillerPaymentStatus.Succeeded, "late", null);
        };
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        await AssertInconclusiveAsync(fixture, payment, outcome);
    }

    [Fact]
    public async Task RecoverDue_CommunicationError_RemainsUnknownAndKeepsHold()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter.OnGetStatus = (_, _) =>
            throw new HttpRequestException("connection reset");
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        await AssertInconclusiveAsync(fixture, payment, outcome);
    }

    [Fact]
    public async Task RetrySchedule_UsesCumulativeOneFiveFifteenMinutesAndStopsAfterThird()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Adapter
            .QueueStatusResponse(BillerPaymentStatus.Unknown)
            .QueueStatusResponse(BillerPaymentStatus.Accepted)
            .QueueStatusResponse(BillerPaymentStatus.NotFound);

        fixture.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(0, fixture.Adapter.StatusCalls);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(1, fixture.Adapter.StatusCalls);
        Assert.Equal(1, payment.RecoveryAttempts);
        Assert.Equal(Start.AddMinutes(5), payment.NextRecoveryAt);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);

        fixture.Clock.Advance(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(59));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(1, fixture.Adapter.StatusCalls);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(2, fixture.Adapter.StatusCalls);
        Assert.Equal(2, payment.RecoveryAttempts);
        Assert.Equal(Start.AddMinutes(15), payment.NextRecoveryAt);

        fixture.Clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(2, fixture.Adapter.StatusCalls);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(3, fixture.Adapter.StatusCalls);
        Assert.Equal(3, payment.RecoveryAttempts);
        Assert.Null(payment.NextRecoveryAt);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);

        // No further automatic query after the third attempt.
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(3, fixture.Adapter.StatusCalls);
        Assert.Equal(0, fixture.Wallet.CompleteCalls);
        Assert.Equal(0, fixture.Wallet.ReleaseCalls);
    }

    [Fact]
    public async Task Recovery_UnsupportedBillerCode_FailsExplicitlyAndRemainsUnknown()
    {
        var fixture = new Fixture(billerCode: "UNKNOWN");
        Payment payment = fixture.AddUnknownPayment();
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome outcome = await fixture.Service.RecoverPaymentAsync(payment.Id);

        Assert.Equal(PaymentRecoveryOutcomeKind.RemainedUnknown, outcome.Kind);
        Assert.Contains("UNKNOWN", outcome.Reason);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
        Assert.Equal(0, fixture.Adapter.StatusCalls);
        Assert.Equal(0, fixture.Wallet.CompleteCalls);
        Assert.Equal(0, fixture.Wallet.ReleaseCalls);
        Assert.Equal(1, payment.RecoveryAttempts);
        Assert.Equal(Start.AddMinutes(5), payment.NextRecoveryAt);
        Assert.Null(payment.RecoveryClaimToken);
    }

    [Fact]
    public async Task Recovery_ConfirmedSuccessButCompleteHoldFails_RemainsUnknownAndRetries()
    {
        var fixture = new Fixture();
        Payment payment = fixture.AddUnknownPayment();
        fixture.Wallet.CompleteResults.Enqueue(WalletResult.Failed(WalletFailure.ConcurrentUpdate));
        fixture.Wallet.CompleteResults.Enqueue(WalletResult.Success());
        fixture.Adapter
            .QueueStatusResponse(BillerPaymentStatus.Succeeded)
            .QueueStatusResponse(BillerPaymentStatus.Succeeded);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        PaymentRecoveryOutcome first = await fixture.Service.RecoverPaymentAsync(payment.Id);

        Assert.Equal(PaymentRecoveryOutcomeKind.RemainedUnknown, first.Kind);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
        Assert.Equal(0, fixture.Wallet.ReleaseCalls);
        Assert.Equal(Start.AddMinutes(5), payment.NextRecoveryAt);

        fixture.Clock.Advance(TimeSpan.FromMinutes(4));
        PaymentRecoveryOutcome second = await fixture.Service.RecoverPaymentAsync(payment.Id);

        Assert.Equal(PaymentRecoveryOutcomeKind.Completed, second.Kind);
        Assert.Equal(PaymentStatus.Completed, payment.Status);
        Assert.Equal(2, fixture.Wallet.CompleteCalls);
        Assert.Equal(1, fixture.Wallet.SuccessfulCompletions);
    }

    private static async Task AssertInconclusiveAsync(
        Fixture fixture,
        Payment payment,
        PaymentRecoveryOutcome outcome)
    {
        Assert.Equal(PaymentRecoveryOutcomeKind.RemainedUnknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
        Assert.Equal(1, fixture.Adapter.StatusCalls);
        Assert.Equal(0, fixture.Wallet.CompleteCalls);
        Assert.Equal(0, fixture.Wallet.ReleaseCalls);
        Assert.Equal(1, payment.RecoveryAttempts);
        Assert.Equal(Start.AddMinutes(5), payment.NextRecoveryAt);
        Assert.Null(payment.RecoveryClaimToken);

        // The payment is eligible for the next scheduled query.
        fixture.Adapter.OnGetStatus = null;
        fixture.Adapter.QueueStatusResponse(BillerPaymentStatus.Succeeded);
        fixture.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(1, await fixture.Service.RecoverDuePaymentsAsync());
        Assert.Equal(PaymentStatus.Completed, payment.Status);
        Assert.Equal(1, fixture.Wallet.SuccessfulCompletions);
    }

    private sealed class Fixture
    {
        private readonly BillerServiceInfo _service;

        public Fixture(string billerCode = "ELECTROCO", TimeSpan? billerTimeout = null)
        {
            Clock = new FakeTimeProvider(Start);
            Store = new InMemoryPaymentRecoveryStore();
            Wallet = new FakeWalletOperations();
            Adapter = new FakeBillerAdapter("ELECTROCO");
            Factory = new RecordingBillerAdapterFactory(new Dictionary<string, IBillerAdapter>
            {
                ["ELECTROCO"] = Adapter
            });
            _service = new BillerServiceInfo(
                Guid.NewGuid(),
                billerCode,
                "ELEC-1",
                true,
                Money.Of(5m),
                Money.Of(10_000m));
            Service = new PaymentRecoveryService(
                Store,
                new FakeBillerCatalog(_service),
                Factory,
                Wallet,
                Clock,
                new PaymentProcessingOptions
                {
                    BillerTimeout = billerTimeout ?? TimeSpan.FromSeconds(10)
                },
                new PaymentRecoveryOptions
                {
                    LeaseDuration = TimeSpan.FromMinutes(2)
                },
                workerId: "test-worker");
        }

        public FakeTimeProvider Clock { get; }
        public InMemoryPaymentRecoveryStore Store { get; }
        public FakeWalletOperations Wallet { get; }
        public FakeBillerAdapter Adapter { get; }
        public RecordingBillerAdapterFactory Factory { get; }
        public PaymentRecoveryService Service { get; }

        public Payment AddUnknownPayment()
        {
            var payment = new Payment(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                _service.Id,
                Money.Of(350m),
                Money.Of(2.50m),
                Money.Of(352.50m),
                Start.AddMinutes(-10));

            payment.TransitionTo(PaymentStatus.FundsHeld, failureReason: null, now: Start.AddMinutes(-5));
            payment.TransitionTo(PaymentStatus.SentToBiller, failureReason: null, now: Start.AddMinutes(-4));
            payment.TransitionTo(PaymentStatus.Unknown, failureReason: null, now: Start);
            Store.Add(payment);
            return payment;
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class InMemoryPaymentRecoveryStore : IPaymentRecoveryStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<Guid, Payment> _payments = new();
        private readonly Dictionary<Guid, Guid?> _claimOwners = new();
        private readonly List<PaymentStatus> _savedStatuses = [];

        public IReadOnlyList<PaymentStatus> SavedStatuses
        {
            get
            {
                lock (_gate)
                {
                    return _savedStatuses.ToList();
                }
            }
        }

        public void Add(Payment payment)
        {
            lock (_gate)
            {
                _payments[payment.Id] = payment;
                _claimOwners[payment.Id] = null;
            }
        }

        public Task<IReadOnlyList<Guid>> FindDueRecoveryIdsAsync(
            DateTimeOffset now,
            int limit,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                IReadOnlyList<Guid> ids = _payments.Values
                    .Where(payment => payment.IsEligibleForRecovery(now))
                    .OrderBy(payment => payment.NextRecoveryAt)
                    .Take(limit)
                    .Select(payment => payment.Id)
                    .ToList();
                return Task.FromResult(ids);
            }
        }

        public Task<Payment?> TryClaimForRecoveryAsync(
            Guid paymentId,
            Guid claimToken,
            string ownerId,
            DateTimeOffset now,
            TimeSpan leaseDuration,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (!_payments.TryGetValue(paymentId, out Payment? payment) ||
                    !payment.ClaimRecovery(claimToken, ownerId, now, leaseDuration))
                {
                    return Task.FromResult<Payment?>(null);
                }

                _claimOwners[paymentId] = claimToken;
                return Task.FromResult<Payment?>(payment);
            }
        }

        public Task<bool> SaveRecoveryAsync(
            Payment payment,
            Guid claimToken,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (!_claimOwners.TryGetValue(payment.Id, out Guid? owner) ||
                    owner != claimToken)
                {
                    return Task.FromResult(false);
                }

                _claimOwners[payment.Id] = payment.RecoveryClaimToken;
                _savedStatuses.Add(payment.Status);
                return Task.FromResult(true);
            }
        }
    }

    private sealed class FakeBillerCatalog(BillerServiceInfo? service) : IBillerCatalog
    {
        public Task<BillerServiceInfo?> FindServiceAsync(
            Guid billerServiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                service is not null && service.Id == billerServiceId ? service : null);
    }

    private sealed class RecordingBillerAdapterFactory(
        IReadOnlyDictionary<string, IBillerAdapter> adapters) : IBillerAdapterFactory
    {
        private readonly Dictionary<string, IBillerAdapter> _adapters =
            new(adapters, StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _requestedCodes = [];

        public IReadOnlyList<string> RequestedCodes
        {
            get
            {
                lock (_requestedCodes)
                {
                    return _requestedCodes.ToList();
                }
            }
        }

        public IBillerAdapter Create(string billerCode)
        {
            lock (_requestedCodes)
            {
                _requestedCodes.Add(billerCode);
            }

            return _adapters.TryGetValue(billerCode, out IBillerAdapter? adapter)
                ? adapter
                : throw new InvalidOperationException(
                    $"No adapter is registered for biller '{billerCode}'.");
        }
    }

    private sealed class FakeBillerAdapter(string billerCode) : IBillerAdapter
    {
        private readonly Queue<BillerPaymentResult> _statusResponses = new();
        private readonly List<string> _statusReferences = [];
        private int _statusCalls;

        public string BillerCode { get; } = billerCode;
        public int StatusCalls => Volatile.Read(ref _statusCalls);

        public IReadOnlyList<string> StatusReferences
        {
            get
            {
                lock (_statusReferences)
                {
                    return _statusReferences.ToList();
                }
            }
        }

        public Func<string, CancellationToken, Task<BillerPaymentResult>>? OnGetStatus { get; set; }

        public FakeBillerAdapter QueueStatusResponse(
            BillerPaymentStatus status,
            string? reason = null,
            string? reference = "REF-1")
        {
            _statusResponses.Enqueue(new BillerPaymentResult(status, reference, reason));
            return this;
        }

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
            lock (_statusReferences)
            {
                _statusReferences.Add(paymentReference);
            }

            if (OnGetStatus is not null)
            {
                return await OnGetStatus(paymentReference, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            lock (_statusResponses)
            {
                if (_statusResponses.Count > 0)
                {
                    return _statusResponses.Dequeue();
                }
            }

            return new BillerPaymentResult(BillerPaymentStatus.Unknown, null, "no answer configured");
        }
    }

    private sealed class FakeWalletOperations : IWalletOperations
    {
        private int _completeCalls;
        private int _successfulCompletions;
        private int _releaseCalls;
        private int _successfulReleases;

        public Queue<WalletResult> CompleteResults { get; } = new();
        public Queue<WalletResult> ReleaseResults { get; } = new();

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
            WalletResult result = ReleaseResults.Count > 0
                ? ReleaseResults.Dequeue()
                : WalletResult.Success();

            if (result.Succeeded)
            {
                Interlocked.Increment(ref _successfulReleases);
            }

            return Task.FromResult(result);
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId)
        {
            Interlocked.Increment(ref _completeCalls);
            WalletResult result = CompleteResults.Count > 0
                ? CompleteResults.Dequeue()
                : WalletResult.Success();

            if (result.Succeeded)
            {
                Interlocked.Increment(ref _successfulCompletions);
            }

            return Task.FromResult(result);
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
}