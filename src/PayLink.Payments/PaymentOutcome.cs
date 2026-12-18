namespace PayLink.Payments;

/// <summary>The answer of the payment flow.</summary>
public enum PaymentOutcomeKind
{
    /// <summary>The request was refused before any payment was created.</summary>
    InvalidRequest,

    /// <summary>Another request with the same key is still processing.</summary>
    InProgress,

    /// <summary>The payment stopped before the biller was called.</summary>
    Rejected,

    /// <summary>The biller confirmed a failure. The hold is kept for the refund flow.</summary>
    Failed,

    /// <summary>The biller outcome is uncertain. The hold is kept for re-query.</summary>
    Unknown,

    /// <summary>The biller confirmed the payment.</summary>
    Completed,

    /// <summary>A completed payment transition was not persisted.</summary>
    PersistenceFailed
}

/// <summary>
/// The answer of one pay request: what happened, which payment it belongs to,
/// and why when the payment did not complete.
/// </summary>
public sealed record PaymentOutcome(
    PaymentOutcomeKind Kind,
    Guid? PaymentId,
    PaymentStatus? Status,
    string? Reason = null,
    bool IsReplay = false)
{
    public bool IsFinal =>
        Kind is PaymentOutcomeKind.InvalidRequest
            or PaymentOutcomeKind.Completed
            or PaymentOutcomeKind.Rejected
            or PaymentOutcomeKind.Failed;
}