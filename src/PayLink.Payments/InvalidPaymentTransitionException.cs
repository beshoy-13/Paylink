namespace PayLink.Payments;

public sealed class InvalidPaymentTransitionException : InvalidOperationException
{
    internal InvalidPaymentTransitionException(
        PaymentStatus currentStatus,
        PaymentStatus attemptedStatus)
        : base($"A payment cannot transition from {currentStatus} to {attemptedStatus}.")
    {
        CurrentStatus = currentStatus;
        AttemptedStatus = attemptedStatus;
    }

    public PaymentStatus CurrentStatus { get; }
    public PaymentStatus AttemptedStatus { get; }
}