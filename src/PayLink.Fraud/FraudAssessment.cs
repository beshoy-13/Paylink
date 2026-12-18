using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class FraudAssessment : IFraudAssessment
{
    private readonly FraudRule _head;
    private readonly TimeProvider _clock;


    public FraudAssessment(
        IFraudActivityStore store,
        PaymentLimitOptions options,
        FraudRuntimeState state,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        _head = BuildChain(store, options, state);
    }

    public async Task<FraudAssessmentDecision> EvaluateAsync(
        FraudAssessmentRequest request,
        CancellationToken cancellationToken = default)
    {

        ArgumentNullException.ThrowIfNull(request);
        var context = new FraudCheckContext(request, _clock.GetUtcNow());
        return await _head.HandleAsync(context, cancellationToken);

    }

    private static FraudRule BuildChain(
        IFraudActivityStore store, PaymentLimitOptions options, FraudRuntimeState state)
    {
        var head = new TemporaryBlockRule(state);
        head.SetNext(new AccountStatusRule(store))
            .SetNext(new AmountLimitsRule(options))
            .SetNext(new VelocityRule(store, state, options))
            .SetNext(new DailyLimitRule(store, options, new CairoDayCalculator()));
        return head;
    }

}