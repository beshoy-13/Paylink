using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class AmountLimitsRule(PaymentLimitOptions options) : FraudRule
{
    protected override Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct)
    {
        Money amount = ctx.Request.BillAmount;

        if (amount < Money.Of(options.MinimumSinglePayment))
            return Deny($"the amount is below the {options.MinimumSinglePayment:0.00} EGP minimum.");
        if (amount > Money.Of(options.MaximumSinglePayment))
            return Deny($"the amount is above the {options.MaximumSinglePayment:0.00} EGP maximum.");

        return Pass();
    }
}