using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class VelocityRule(IFraudActivityStore store,
        FraudRuntimeState state,
        PaymentLimitOptions options) : FraudRule
{
    protected override async Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct)
    {
        Guid accountId = ctx.Request.AccountId;
        if (!state.IsSeeded(accountId))
        {
            // First time since startup: load recent persisted payments once.
            var recent = await store.GetPaymentsSinceAsync(accountId, ctx.Now - options.VelocityWindow, ct);
            state.SeedIfNew(accountId, recent.Select(p => p.CreatedAt).Where(t => t <= ctx.Now));
        }
        bool blocked = state.RegisterAttempt(
            accountId,
            ctx.Now,
            options.VelocityWindow,
            options.VelocityPaymentCount,
            options.VelocityBlockDuration);

        return blocked ? await Deny("account blocked") : await Pass();
    }
}