namespace PayLink.Payments;

public enum PaymentIdempotencyStatus
{
    InProgress,
    Completed
}

public sealed class PaymentIdempotency
{
    // Constructor for the persistence layer. Fields are set from the database.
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
        UpdatedAt = createdAt;
        Status = PaymentIdempotencyStatus.InProgress;
    }

    public Guid AccountId { get; }
    public string Key { get; }
    public string RequestFingerprint { get; }
    public Guid PaymentId { get; }
    public Payment Payment { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public PaymentIdempotencyStatus Status { get; private set; }

    /// <summary>
    /// True when the claim has stayed in progress longer than the allowed
    /// window, so a retry may take it over.
    /// </summary>
    public bool IsStale(DateTimeOffset now, TimeSpan staleAfter) =>
        Status == PaymentIdempotencyStatus.InProgress && now - UpdatedAt > staleAfter;

    /// <summary>Takes over a stale in-progress claim.</summary>
    public void Reclaim(DateTimeOffset now)
    {
        if (Status != PaymentIdempotencyStatus.InProgress)
        {
            throw new InvalidOperationException(
                "Only an in-progress idempotency entry can be reclaimed.");
        }

        UpdatedAt = now;
    }

    public void MarkCompleted()
    {
        if (Status != PaymentIdempotencyStatus.InProgress)
        {
            throw new InvalidOperationException("Only an in-progress idempotency entry can be completed.");
        }

        Status = PaymentIdempotencyStatus.Completed;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}