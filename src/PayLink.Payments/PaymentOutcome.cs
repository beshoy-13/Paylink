namespace PayLink.Payments;

/// <summary>The answer of one pay request.</summary>
public enum PaymentOutcomeKind
{
    /// <summary>The biller confirmed the payment.</summary>
    Completed,

    /// <summary>The payment stopped before the biller was called.</summary>
    Rejected,

    /// <summary>The biller refused, and the hold was released.</summary>
    Failed,

    /// <summary>The biller did not answer clearly. The hold stays.</summary>
    Unknown,

    /// <summary>Another request with the same key is still running.</summary>
    InProgress
}

/// <summary>
/// The answer of one pay request: what happened, which payment, and why when
/// the payment did not complete.
/// </summary>
public sealed record PaymentOutcome(
    PaymentOutcomeKind Kind,
    Guid PaymentId,
    PaymentStatus Status,
    string? Reason = null)
{
    public bool IsFinal =>
        Kind is PaymentOutcomeKind.Completed or PaymentOutcomeKind.Rejected
            or PaymentOutcomeKind.Failed;
}