using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Catalog;
using PayLink.Fraud;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Payments.Tests;

public class PaymentOrchestratorTests
{
    private static readonly Money BillAmount = Money.Of(350m);
    private static readonly Money Fee = Money.Of(2.50m);
    private static readonly Money Total = Money.Of(352.50m);

    [Fact]
    public async Task PayAsync_ClearSuccess_CompletesThePaymentAndChargesTheHold()
    {
        var fixture = new Fixture(BillerPaymentStatus.Succeeded);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        Assert.Equal(PaymentStatus.Completed, outcome.Status);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(Total, fixture.Wallet.Holds[0].Total);
        Assert.Equal(1, fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_UnknownService_RejectsBeforeAnyMoneyMoves()
    {
        var fixture = new Fixture(BillerPaymentStatus.Succeeded, serviceExists: false);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal(PaymentStatus.Rejected, outcome.Status);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_InactiveService_Rejects()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            service: new BillerService(
                Guid.NewGuid(), "ELECTROCO", "ELEC-1", false,
                Money.Of(5m), Money.Of(10_000m)));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Empty(fixture.Wallet.Holds);
    }

    [Fact]
    public async Task PayAsync_AmountAboveTheServiceRange_Rejects()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            service: new BillerService(
                Guid.NewGuid(), "ELECTROCO", "ELEC-1", true,
                Money.Of(5m), Money.Of(100m)));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Empty(fixture.Wallet.Holds);
    }

    [Fact]
    public async Task PayAsync_FraudRefusal_RejectsWithTheReason()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            fraudDecision: FraudDecision.Deny("daily limit of 5,000 EGP exceeded"));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal("daily limit of 5,000 EGP exceeded", outcome.Reason);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_HoldFails_RejectsAndNeverCallsTheBiller()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            holdResult: WalletResult.Failed(WalletFailure.InsufficientFunds));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal("insufficient funds", outcome.Reason);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_WalletMissing_Rejects()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            walletExists: false);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_BillerRefuses_FailsThePaymentAndReleasesTheHoldOnce()
    {
        var fixture = new Fixture(BillerPaymentStatus.Refused);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, outcome.Status);
        Assert.Equal(1, fixture.Wallet.Releases);
        Assert.Equal(0, fixture.Wallet.Completions);
    }

    [Fact]
    public async Task PayAsync_BillerAccepted_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(BillerPaymentStatus.Accepted);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(0, fixture.Wallet.Completions);
    }

    [Fact]
    public async Task PayAsync_BillerTooSlow_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            billerDelay: TimeSpan.FromSeconds(5),
            billerTimeout: TimeSpan.FromMilliseconds(50));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Wallet.Releases);
    }

    [Fact]
    public async Task PayAsync_DuplicateRequest_CreatesOnePaymentAndOneHold()
    {
        var fixture = new Fixture(BillerPaymentStatus.Succeeded);

        var first = await fixture.Orchestrator.PayAsync(fixture.Command);
        var second = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(first.PaymentId, second.PaymentId);
        Assert.Single(fixture.Payments.Payments);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_SameKeyWithDifferentAmount_ThrowsConflict()
    {
        var fixture = new Fixture(BillerPaymentStatus.Succeeded);

        await fixture.Orchestrator.PayAsync(fixture.Command);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            fixture.Orchestrator.PayAsync(fixture.Command with { Amount = Money.Of(99m) }));
    }

    private sealed class Fixture
    {
        public Fixture(
            BillerPaymentStatus billerStatus,
            bool serviceExists = true,
            BillerService? service = null,
            FraudDecision? fraudDecision = null,
            WalletResult? holdResult = null,
            bool walletExists = true,
            TimeSpan billerDelay = default,
            TimeSpan? billerTimeout = null)
        {
            ServiceId = Guid.NewGuid();

            Adapter = new FakeAdapter(billerStatus, billerDelay);
            Wallet = new FakeWalletOperations(holdResult ?? WalletResult.Success());

            var resolvedService = service ?? new BillerService(
                ServiceId, "ELECTROCO", "ELEC-1", true,
                Money.Of(5m), Money.Of(10_000m));

            Orchestrator = new PaymentOrchestrator(
                new PaymentIdempotencyService(Idempotency),
                new FakeCatalog(serviceExists ? resolvedService : null),
                new FakeFraudCheck(fraudDecision ?? FraudDecision.Allow()),
                Wallet,
                new FakeWalletLocator(walletExists ? Guid.NewGuid() : null),
                new FakeAdapterFactory(Adapter),
                Payments,
                new PaymentProcessingOptions
                {
                    BillerTimeout = billerTimeout ?? TimeSpan.FromSeconds(10)
                });

            Command = new PaymentCommand(
                Guid.NewGuid(),
                null,
                ServiceId,
                BillAmount,
                Fee,
                Total,
                "key-1");
        }

        public Guid ServiceId { get; }
        public FakeAdapter Adapter { get; }
        public FakeWalletOperations Wallet { get; }
        public InMemoryPaymentStore Payments { get; } = new();
        public InMemoryIdempotencyStore Idempotency { get; } = new();
        public PaymentOrchestrator Orchestrator { get; }
        public PaymentCommand Command { get; }
    }

    private sealed class FakeCatalog : IBillerCatalog
    {
        private readonly BillerService? _service;

        public FakeCatalog(BillerService? service) => _service = service;

        public Task<BillerService?> FindServiceAsync(
            Guid billerServiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _service is not null && _service.Id == billerServiceId
                    ? _service
                    : null);
    }

    private sealed class FakeFraudCheck : IFraudCheck
    {
        private readonly FraudDecision _decision;

        public FakeFraudCheck(FraudDecision decision) => _decision = decision;

        public Task<FraudDecision> EvaluateAsync(
            FraudCheckRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_decision);
    }

    private sealed class FakeWalletLocator : IWalletLocator
    {
        private readonly Guid? _walletId;

        public FakeWalletLocator(Guid? walletId) => _walletId = walletId;

        public Task<Guid?> FindWalletIdAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_walletId);
    }

    private sealed class FakeWalletOperations : IWalletOperations
    {
        private readonly WalletResult _holdResult;

        public FakeWalletOperations(WalletResult holdResult) => _holdResult = holdResult;

        public List<(Guid WalletId, Guid PaymentId, Money Total)> Holds { get; } = [];

        public int Releases { get; private set; }

        public int Completions { get; private set; }

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            throw new NotSupportedException();

        public Task<WalletResult> PlaceHoldAsync(
            Guid walletId,
            Guid paymentId,
            Money total)
        {
            Holds.Add((walletId, paymentId, total));
            return Task.FromResult(_holdResult);
        }

        public Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        {
            Releases++;
            return Task.FromResult(WalletResult.Success());
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId)
        {
            Completions++;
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

    private sealed class FakeAdapterFactory : IBillerAdapterFactory
    {
        private readonly IBillerAdapter _adapter;

        public FakeAdapterFactory(IBillerAdapter adapter) => _adapter = adapter;

        public IBillerAdapter Create(string billerCode) => _adapter;
    }

    private sealed class FakeAdapter : IBillerAdapter
    {
        private readonly BillerPaymentStatus _status;
        private readonly TimeSpan _delay;

        public FakeAdapter(BillerPaymentStatus status, TimeSpan delay)
        {
            _status = status;
            _delay = delay;
        }

        public string BillerCode => "ELECTROCO";

        public int PayCalls { get; private set; }

        public Task<BillInquiryResult> InquireAsync(
            BillInquiryRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default)
        {
            PayCalls++;

            if (_delay > TimeSpan.Zero)
            {
                await Task.Delay(_delay, cancellationToken);
            }

            return new BillerPaymentResult(_status, "REF-1", null);
        }

        public Task<BillerPaymentResult> GetStatusAsync(
            string paymentReference,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryPaymentStore : IPaymentStore
    {
        private readonly Dictionary<Guid, Payment> _payments = [];

        public IReadOnlyCollection<Payment> Payments => _payments.Values;

        public Task SaveAsync(
            Payment payment,
            CancellationToken cancellationToken = default)
        {
            _payments[payment.Id] = payment;
            return Task.CompletedTask;
        }

        public Task<Payment?> FindAsync(
            Guid paymentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _payments.TryGetValue(paymentId, out var payment)
                    ? payment
                    : null);
    }

    private sealed class InMemoryIdempotencyStore : IPaymentIdempotencyStore
    {
        private readonly Dictionary<(Guid AccountId, string Key), PaymentIdempotency>
            _entries = [];

        public Task<PaymentIdempotency?> FindAsync(
            Guid accountId,
            string key,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _entries.TryGetValue((accountId, key), out var entry)
                    ? entry
                    : null);

        public Task<bool> TryStartAsync(
            PaymentIdempotency entry,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _entries.TryAdd((entry.AccountId, entry.Key), entry));

        public Task CompleteAsync(
            Guid accountId,
            string key,
            Guid paymentId,
            CancellationToken cancellationToken = default)
        {
            if (!_entries.TryGetValue((accountId, key), out var entry) ||
                entry.PaymentId != paymentId)
            {
                throw new InvalidOperationException(
                    "The idempotency entry does not match the payment.");
            }

            entry.MarkCompleted();
            return Task.CompletedTask;
        }
    }
}