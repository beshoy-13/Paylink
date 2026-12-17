using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Api.IntegrationTests;

internal static class PaymentIntegrationFakes
{
    public static IBillerCatalog CatalogFor(Guid serviceId, string billerCode = "ELECTROCO", string serviceCode = "ELEC-1") =>
        new FakeBillerCatalog(new BillerServiceInfo(
            serviceId,
            billerCode,
            serviceCode,
            IsActive: true,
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
    public IBillerAdapter Create(string billerCode) => adapter;
}

internal sealed class ControllableBillerAdapter : IBillerAdapter
{
    private readonly BillerPaymentStatus _status;
    private readonly TimeSpan _delay;
    private readonly string? _reason;
    private readonly string? _reference;
    private readonly bool _respectCancellation;
    private readonly bool _waitForRelease;
    private int _payCalls;

    public ControllableBillerAdapter(
        BillerPaymentStatus status,
        TimeSpan delay = default,
        string? reason = null,
        string? reference = "REF-TEST-1",
        bool respectCancellation = true,
        bool waitForRelease = false)
    {
        _status = status;
        _delay = delay;
        _reason = reason;
        _reference = reference;
        _respectCancellation = respectCancellation;
        _waitForRelease = waitForRelease;
    }

    public string BillerCode => "ELECTROCO";

    public int PayCalls => Volatile.Read(ref _payCalls);

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

    public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
