using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class DailyLimitRule(
    IFraudActivityStore store,
    PaymentLimitOptions options,
    CairoDayCalculator cairoDay) : FraudRule
{
    internal static bool CountsTowardLimit(PaymentStatus s) =>
        s is PaymentStatus.Completed or PaymentStatus.FundsHeld
          or PaymentStatus.SentToBiller or PaymentStatus.Unknown;

    protected override async Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct)
    {
        DateTimeOffset dayStart = cairoDay.StartOfDayUtc(ctx.Now);
        var payments = await store.GetPaymentsSinceAsync(ctx.Request.AccountId, dayStart, ct);

        Money spent = Money.Zero;
        foreach (var p in payments)
            if (CountsTowardLimit(p.Status) && p.CreatedAt >= dayStart)
                spent += p.Amount;

        decimal limit = ctx.Account!.VerificationLevel == VerificationLevel.Verified
            ? options.VerifiedDailyLimit
            : options.BasicDailyLimit;

        if (spent + ctx.Request.BillAmount > Money.Of(limit))
        {
            string formatted = limit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return FraudAssessmentDecision.Deny($"daily limit of {formatted} EGP exceeded");
        }

        return null;
    }
}