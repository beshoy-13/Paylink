namespace PayLink.Fraud;

public sealed record PaymentLimitUpdateResult(
    bool Succeeded,
    decimal? OldValue,
    decimal? NewValue,
    string? Error);

public interface IPaymentLimitConfigurationStore
{
    Task<PaymentLimitUpdateResult> UpdateBasicDailyLimitAsync(
        decimal limit,
        CancellationToken cancellationToken = default);

    Task<PaymentLimitUpdateResult> UpdateVerifiedDailyLimitAsync(
        decimal limit,
        CancellationToken cancellationToken = default);

    Task<PaymentLimitUpdateResult> UpdateMinimumSinglePaymentAsync(
        decimal limit,
        CancellationToken cancellationToken = default);

    Task<PaymentLimitUpdateResult> UpdateMaximumSinglePaymentAsync(
        decimal limit,
        CancellationToken cancellationToken = default);
}