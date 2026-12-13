using PayLink.SharedKernel;

namespace PayLink.Fraud;

/// <summary>What the payment flow asks the fraud rules to look at.</summary>
public sealed record FraudCheckRequest(
    Guid AccountId,
    Guid? AgentAccountId,
    Guid BillerServiceId,
    Money TotalAmount,
    DateTimeOffset RequestedAt);

/// <summary>The answer of the fraud rules. A refusal always carries a reason.</summary>
public sealed record FraudDecision(bool Allowed, string? Reason)
{
    public static FraudDecision Allow() => new(true, null);

    public static FraudDecision Deny(string reason) => new(false, reason);
}

/// <summary>Port owned by the Fraud module.</summary>
public interface IFraudCheck
{
    Task<FraudDecision> EvaluateAsync(
        FraudCheckRequest request,
        CancellationToken cancellationToken = default);
}