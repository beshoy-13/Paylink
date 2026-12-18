using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Api.IntegrationTests;

internal static class PaymentIntegrationFakes
{
    public static IBillerCatalog CatalogFor(
        Guid serviceId,
        string billerCode = "ELECTROCO",
        string serviceCode = "ELEC-1",
        bool isActive = true) =>
        new FakeBillerCatalog(new BillerServiceInfo(
            serviceId,
            billerCode,
            serviceCode,
            IsActive: isActive,
            MinAmount: Money.Of(5m),
            MaxAmount: Money.Of(10_000m)));

    public static IFraudAssessment AllowFraud() => new FakeFraudAssessment(FraudAssessmentDecision.Allow());

    public static IWalletLocator WalletLocatorFor(Guid accountId, Guid walletId) => new FakeWalletLocator(accountId, walletId);

    public static IFeeCalculation FixedFee(decimal amount) => new FakeFeeCalculation(Money.Of(amount));

    private sealed class FakeBillerCatalog(BillerServiceInfo? service) : IBillerCatalog
    {
        public Task<BillerServiceInfo?> FindServiceAsync(Guid billerServiceId, CancellationToken cancellationToken = default)
            => Task.FromResult(service is not null && service.Id == billerServiceId ? service : null);
    }

    private sealed class FakeFraudAssessment(FraudAssessmentDecision decision) : IFraudAssessment
    {
        public Task<FraudAssessmentDecision> EvaluateAsync(FraudAssessmentRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(decision);
    }

    private sealed class FakeWalletLocator(Guid accountId, Guid walletId) : IWalletLocator
    {
        public Task<Guid?> FindWalletIdAsync(Guid requestedAccountId, CancellationToken cancellationToken = default)
            => Task.FromResult(requestedAccountId == accountId ? (Guid?)walletId : null);
    }

    private sealed class FakeFeeCalculation(Money fee) : IFeeCalculation
    {
        public Money CalculateFee(Guid billerServiceId, Money amount) => fee;
        public Money CalculateAgentCommission(Money feeAmount) => feeAmount * 0.4m;
    }
}

internal sealed class ControllableBillerAdapterFactory(IBillerAdapter adapter) : IBillerAdapterFactory
{
    /// <summary>
    /// Resolves the single controlled adapter only for the biller code it actually
    /// represents. An unknown code is a test-setup error, not a reason to hand back
    /// the wrong adapter and silently exercise a different biller.
    /// </summary>
    public IBillerAdapter Create(string billerCode)
        => string.Equals(billerCode, adapter.BillerCode, StringComparison.OrdinalIgnoreCase)
            ? adapter
            : throw new InvalidOperationException(
                $"No controllable biller adapter is registered for biller code '{billerCode}'. " +
                $"The configured adapter only supports '{adapter.BillerCode}'.");
}

internal sealed class ControllableBillerAdapter : IBillerAdapter
{
    private readonly BillerPaymentStatus _status;
    private readonly TimeSpan _delay;
    private readonly string? _reason;
    private readonly string? _reference;
    private readonly bool _respectCancellation;
    private readonly bool _waitForRelease;
    private readonly Queue<BillerPaymentResult> _statusResponses = new();
    private readonly List<string> _statusReferences = [];
    private int _payCalls;
    private int _statusCalls;

    public ControllableBillerAdapter(
        BillerPaymentStatus status,
        TimeSpan delay = default,
        string? reason = null,
        string? reference = "REF-TEST-1",
        bool respectCancellation = true,
        bool waitForRelease = false,
        string billerCode = "ELECTROCO")
    {
        _status = status;
        _delay = delay;
        _reason = reason;
        _reference = reference;
        _respectCancellation = respectCancellation;
        _waitForRelease = waitForRelease;
        BillerCode = billerCode;
    }

    public string BillerCode { get; }

    public int PayCalls => Volatile.Read(ref _payCalls);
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

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void QueueStatusResponse(BillerPaymentStatus status, string? reason = null, string? reference = null) =>
        _statusResponses.Enqueue(new BillerPaymentResult(status, reference, reason));

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public async Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _payCalls);
        Started.TrySetResult();

        if (_delay > TimeSpan.Zero)
        {
            if (_respectCancellation)
                await Task.Delay(_delay, cancellationToken);
            else
                await Task.Delay(_delay);
        }
        else if (_waitForRelease)
        {
            if (_respectCancellation)
                await Release.Task.WaitAsync(cancellationToken);
            else
                await Release.Task;
        }

        return new BillerPaymentResult(_status, _status == BillerPaymentStatus.Refused ? null : _reference, _reason);
    }

    public async Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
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

        if (_delay > TimeSpan.Zero)
        {
            if (_respectCancellation)
                await Task.Delay(_delay, cancellationToken);
            else
                await Task.Delay(_delay);
        }

        lock (_statusResponses)
        {
            if (_statusResponses.Count > 0)
            {
                return _statusResponses.Dequeue();
            }
        }

        return new BillerPaymentResult(_status, _status == BillerPaymentStatus.Refused ? null : _reference, _reason);
    }
}