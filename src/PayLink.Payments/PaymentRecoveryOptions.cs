namespace PayLink.Payments;

/// <summary>Execution rules for the Unknown-payment recovery worker.</summary>
public sealed class PaymentRecoveryOptions
{
    /// <summary>
    /// Small safety margin required between the biller timeout and the
    /// recovery lease so a query that finishes near its timeout does not
    /// compete with lease expiry.
    /// </summary>
    public static readonly TimeSpan MinimumLeaseMargin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a worker owns a claimed payment. A lease is longer than the
    /// biller timeout, so an active query does not lose ownership.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Maximum number of due payments processed in one sweep.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>How often the background worker looks for due payments.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Delay before another attempt to release a hold for a Failed payment
    /// whose previous release attempt did not succeed.
    /// </summary>
    public TimeSpan ReleaseRetryDelay { get; set; } = PaymentRecoverySchedule.RefundRetryDelay;

    /// <summary>
    /// Maximum number of automatic hold-release attempts for a Failed payment.
    /// When the limit is reached the payment stays Failed for manual
    /// intervention and automatic retries stop.
    /// </summary>
    public int MaxReleaseAttempts { get; set; } = 5;

    /// <summary>Validates the recovery options against the payment processing rules.</summary>
    public void Validate(PaymentProcessingOptions processingOptions)
    {
        ArgumentNullException.ThrowIfNull(processingOptions);

        if (processingOptions.BillerTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processingOptions), "The biller timeout must be greater than zero.");
        }

        if (LeaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LeaseDuration), "The recovery lease duration must be greater than zero.");
        }

        if (LeaseDuration < processingOptions.BillerTimeout + MinimumLeaseMargin)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LeaseDuration),
                $"The recovery lease duration must be at least the biller timeout plus the {MinimumLeaseMargin} safety margin. " +
                $"BillerTimeout={processingOptions.BillerTimeout} LeaseDuration={LeaseDuration}.");
        }

        if (BatchSize <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize), "The recovery batch size must be greater than zero.");
        }

        if (SweepInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SweepInterval), "The recovery sweep interval must be greater than zero.");
        }

        if (ReleaseRetryDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReleaseRetryDelay), "The release retry delay must be greater than zero.");
        }

        if (MaxReleaseAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxReleaseAttempts), "The maximum release attempts must be greater than zero.");
        }
    }
}