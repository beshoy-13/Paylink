namespace PayLink.Payments;

/// <summary>Execution rules for the Unknown-payment recovery worker.</summary>
public sealed class PaymentRecoveryOptions
{
    /// <summary>
    /// How long a worker owns a claimed payment. A lease is longer than the
    /// biller timeout, so an active query does not lose ownership.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Maximum number of due payments processed in one sweep.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>How often the background worker looks for due payments.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromSeconds(30);
}