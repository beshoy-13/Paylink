using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class PaymentLimitConfigurationStore : IPaymentLimitConfigurationStore
{
    private readonly PaymentLimitOptions _options;

    public PaymentLimitConfigurationStore(PaymentLimitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public Task<PaymentLimitUpdateResult> UpdateBasicDailyLimitAsync(
        decimal limit,
        CancellationToken cancellationToken = default) =>
        Update(
            limit,
            () => _options.BasicDailyLimit,
            value => _options.BasicDailyLimit = value,
            "Basic daily limit");

    public Task<PaymentLimitUpdateResult> UpdateVerifiedDailyLimitAsync(
        decimal limit,
        CancellationToken cancellationToken = default) =>
        Update(
            limit,
            () => _options.VerifiedDailyLimit,
            value => _options.VerifiedDailyLimit = value,
            "Verified daily limit");

    public Task<PaymentLimitUpdateResult> UpdateMinimumSinglePaymentAsync(
        decimal limit,
        CancellationToken cancellationToken = default) =>
        Update(
            limit,
            () => _options.MinimumSinglePayment,
            value => _options.MinimumSinglePayment = value,
            "Minimum single payment");

    public Task<PaymentLimitUpdateResult> UpdateMaximumSinglePaymentAsync(
        decimal limit,
        CancellationToken cancellationToken = default) =>
        Update(
            limit,
            () => _options.MaximumSinglePayment,
            value => _options.MaximumSinglePayment = value,
            "Maximum single payment");

    private static Task<PaymentLimitUpdateResult> Update(
        decimal limit,
        Func<decimal> getOld,
        Action<decimal> set,
        string name)
    {
        if (limit < 0m)
            return Task.FromResult(new PaymentLimitUpdateResult(
                false,
                null,
                null,
                $"{name} must not be negative."));

        decimal oldValue = getOld();
        set(limit);
        return Task.FromResult(new PaymentLimitUpdateResult(
            true,
            oldValue,
            limit,
            null));
    }
}