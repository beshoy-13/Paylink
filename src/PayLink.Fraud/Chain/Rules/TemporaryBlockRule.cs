using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class TemporaryBlockRule(FraudRuntimeState state) : FraudRule
{
    protected override Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct) =>
        state.IsBlocked(ctx.Request.AccountId, ctx.Now) ? Deny("account blocked") : Pass();
}