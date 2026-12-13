namespace PayLink.Payments;

/// <summary>Timing rules of the payment flow.</summary>
public sealed class PaymentProcessingOptions
{
    /// <summary>
    /// How long the flow waits for a biller answer. After this the payment
    /// becomes Unknown and the hold stays. US-16 sets it to 10 seconds.
    /// </summary>
    public TimeSpan BillerTimeout { get; set; } = TimeSpan.FromSeconds(10);
}