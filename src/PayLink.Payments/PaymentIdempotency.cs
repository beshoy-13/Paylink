namespace PayLink.Payments;

public enum PaymentIdempotencyStatus
{
    InProgress,
    Completed
}

public sealed class PaymentIdempotency
{
    // Used only by the persistence layer to rehydrate an existing entry.
    private PaymentIdempotency()
    {
        Key = string.Empty;
        RequestFingerprint = string.Empty;
        Payment = null!;
    }

    public PaymentIdempotency(
        Guid accountId,
        string key,
        string requestFingerprint,
        Payment payment,
        DateTimeOffset createdAt)
    {
        AccountId = accountId;
        Key = key;
        RequestFingerprint = requestFingerprint;
        Payment = payment;
        PaymentId = payment.Id;
        CreatedAt = createdAt;
        Status = PaymentIdempotencyStatus.InProgress;
    }

    public Guid AccountId { get; }
    public string Key { get; }
    public string RequestFingerprint { get; }
    public Guid PaymentId { get; }
    public Payment Payment { get; }
    public DateTimeOffset CreatedAt { get; }
    public PaymentIdempotencyStatus Status { get; private set; }

    public void MarkCompleted()
    {
        if (Status != PaymentIdempotencyStatus.InProgress)
        {
            throw new InvalidOperationException("Only an in-progress idempotency entry can be completed.");
        }

        Status = PaymentIdempotencyStatus.Completed;
    }
}