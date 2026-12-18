using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class FraudStatusQuery(
    IFraudActivityStore store,
    PaymentLimitOptions options,
    FraudRuntimeState state,
    CairoDayCalculator cairoDay,
    TimeProvider clock) : IFraudStatusQuery
{
    public async Task<Result<FraudStatus>> GetAsync(Guid accountId, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();

        FraudAccountSnapshot? account = await store.GetAccountAsync(accountId, ct);
        if (account is null)
            return Result.Fail<FraudStatus>("account.not_found", "The account was not found.");

        DateTimeOffset dayStart = cairoDay.StartOfDayUtc(now);
        var payments = await store.GetPaymentsSinceAsync(accountId, dayStart, ct);

        Money spent = Money.Zero;
        foreach (var p in payments)
            if (DailyLimitRule.CountsTowardLimit(p.Status) && p.CreatedAt >= dayStart)
                spent += p.Amount;

        decimal limit = account.VerificationLevel == VerificationLevel.Verified
            ? options.VerifiedDailyLimit : options.BasicDailyLimit;

        DateTimeOffset? until = state.GetBlockedUntil(accountId, now);

        return Result.Ok(new FraudStatus(
            accountId,
            account.Status == AccountStatus.Blocked,
            until is not null,
            until,
            limit,
            spent.Amount,
            Math.Max(0m, limit - spent.Amount)));
    }
}