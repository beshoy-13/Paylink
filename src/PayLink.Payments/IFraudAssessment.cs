using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>What the payment flow asks the risk rules to inspect.</summary>
public sealed record FraudAssessmentRequest(
    Guid AccountId,
    Guid? AgentAccountId,
    Guid BillerServiceId,
    Money BillAmount,
    DateTimeOffset RequestedAt);

/// <summary>The risk answer. A refusal always carries a reason.</summary>
public sealed record FraudAssessmentDecision(bool Allowed, string? Reason)
{
    public static FraudAssessmentDecision Allow() => new(true, null);

    public static FraudAssessmentDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Port the payment flow uses to run the Fraud module's checks. The Fraud
/// module owns the rules; this abstraction keeps the flow testable and
/// independent of the rule implementation.
/// </summary>
public interface IFraudAssessment
{
    Task<FraudAssessmentDecision> EvaluateAsync(
        FraudAssessmentRequest request,
        CancellationToken cancellationToken = default);
}