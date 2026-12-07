namespace PayLink.Payments;

public enum PaymentStatus
{
    Initiated,
    FundsHeld,
    SentToBiller,
    Completed,
    Rejected,
    Failed,
    Unknown,
    Refunded
}