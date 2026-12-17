using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed class FraudAssessment : IFraudAssessment
{
    private readonly IFraudActivityStore _store;
    private readonly PaymentLimitOptions _options;
    private readonly FraudRuntimeState _state;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _cairo;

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

        _store = store;
        _options = options;
        _state = state;
        _clock = clock;
        _cairo = GetCairoTimeZone();
    }

    public async Task<FraudAssessmentDecision> EvaluateAsync(
        FraudAssessmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset now = _clock.GetUtcNow();
        _state.ClearExpiredBlock(request.AccountId, now);

        DateTimeOffset? blockedUntil = _state.GetBlock(request.AccountId);
        if (blockedUntil is not null)
            return FraudAssessmentDecision.Deny("account blocked");

        _state.RecordAttempt(request.AccountId, now);

        if (request.BillAmount < Money.Of(_options.MinimumSinglePayment))
            return FraudAssessmentDecision.Deny(
                $"the amount is below the {_options.MinimumSinglePayment:0.00} EGP minimum.");
        if (request.BillAmount > Money.Of(_options.MaximumSinglePayment))
            return FraudAssessmentDecision.Deny(
                $"the amount is above the {_options.MaximumSinglePayment:0.00} EGP maximum.");

        FraudAccountSnapshot? account =
            await _store.GetAccountAsync(request.AccountId, cancellationToken);
        if (account is null)
            return FraudAssessmentDecision.Deny("the account was not found.");
        if (account.Status == AccountStatus.Blocked)
            return FraudAssessmentDecision.Deny("account blocked");

        IReadOnlyList<FraudPaymentActivity> payments =
            await _store.GetPaymentsAsync(request.AccountId, cancellationToken);

        Money spent = Money.Zero;
        DateOnly cairoToday = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(now, _cairo).DateTime);

        foreach (FraudPaymentActivity payment in payments)
        {
            if (payment.Status is not (
                PaymentStatus.Completed or
                PaymentStatus.FundsHeld or
                PaymentStatus.SentToBiller or
                PaymentStatus.Unknown))
                continue;

            DateOnly paymentDay = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(payment.CreatedAt, _cairo).DateTime);
            if (paymentDay == cairoToday)
                spent += payment.Amount;
        }

        decimal dailyLimit = account.VerificationLevel == VerificationLevel.Verified
            ? _options.VerifiedDailyLimit
            : _options.BasicDailyLimit;

        if (spent + request.BillAmount > Money.Of(dailyLimit))
        {
            string formattedLimit = dailyLimit.ToString(
                "N0",
                System.Globalization.CultureInfo.InvariantCulture);
            return FraudAssessmentDecision.Deny(
                $"daily limit of {formattedLimit} EGP exceeded");
        }

        var attempts = payments
            .Select(payment => payment.CreatedAt)
            .Concat(_state.GetAttempts(request.AccountId))
            .Where(attempt => now - attempt >= TimeSpan.Zero
                && now - attempt <= _options.VelocityWindow)
            .GroupBy(attempt => new
            {
                attempt.Year,
                attempt.Month,
                attempt.Day,
                attempt.Hour,
                attempt.Minute,
                attempt.Second,
                attempt.Offset
            })
            .Select(group => group.First())
            .ToList();

        if (attempts.Count > _options.VelocityPaymentCount)
        {
            DateTimeOffset until = now + _options.VelocityBlockDuration;
            _state.SetBlock(request.AccountId, until);
            return FraudAssessmentDecision.Deny("account blocked");
        }

        return FraudAssessmentDecision.Allow();
    }

    private static TimeZoneInfo GetCairoTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }
}