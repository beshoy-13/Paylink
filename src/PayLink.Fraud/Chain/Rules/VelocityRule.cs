using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class VelocityRule(FraudRuntimeState state, PaymentLimitOptions options) : FraudRule
{
    protected override Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct)
    {
        bool blocked = state.RegisterAttempt(
            ctx.Request.AccountId,
            ctx.Now,
            options.VelocityWindow,
            options.VelocityPaymentCount,
            options.VelocityBlockDuration);

        return blocked ? Deny("account blocked") : Pass();
    }
}