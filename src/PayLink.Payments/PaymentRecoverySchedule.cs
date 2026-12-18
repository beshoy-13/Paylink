namespace PayLink.Payments;

/// <summary>
/// Retry offsets for an Unknown payment. The offsets are cumulative from the
/// moment the payment became Unknown: 1, 5 and 15 minutes.
/// </summary>
internal static class PaymentRecoverySchedule
{
    public static readonly TimeSpan[] RetryOffsets =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15)
    ];

    /// <summary>
    /// Delay before another attempt to release a hold for a Failed payment
    /// whose previous release attempt did not succeed.
    /// </summary>
    public static readonly TimeSpan RefundRetryDelay = TimeSpan.FromMinutes(1);
}