namespace PayLink.Payments;

/// <summary>Timing rules of the payment flow.</summary>
public sealed class PaymentProcessingOptions
{
    /// <summary>
    /// How long the flow waits for a biller answer before treating the outcome
    /// as uncertain (US-16 sets the requirement to 10 seconds).
    /// </summary>
    public TimeSpan BillerTimeout { get; set; } = TimeSpan.FromSeconds(10);
}