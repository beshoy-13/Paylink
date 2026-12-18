using PayLink.Payments;

namespace PayLink.Fraud;

public abstract class FraudRule
{
    private FraudRule? _next;

    public FraudRule SetNext(FraudRule next)
    {
        _next = next;
        return next; // allows a.SetNext(b).SetNext(c)
    }

    public async Task<FraudAssessmentDecision> HandleAsync(
        FraudCheckContext context, CancellationToken cancellationToken)
    {
        FraudAssessmentDecision? denial = await CheckAsync(context, cancellationToken);
        if (denial is not null)
            return denial;

        return _next is null
            ? FraudAssessmentDecision.Allow()
            : await _next.HandleAsync(context, cancellationToken);
    }

    /// <summary>Return a Deny to stop the chain, or null to pass to the next rule.</summary>
    protected abstract Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext context, CancellationToken cancellationToken);

    protected static Task<FraudAssessmentDecision?> Pass() =>
        Task.FromResult<FraudAssessmentDecision?>(null);

    protected static Task<FraudAssessmentDecision?> Deny(string reason) =>
        Task.FromResult<FraudAssessmentDecision?>(FraudAssessmentDecision.Deny(reason));
}