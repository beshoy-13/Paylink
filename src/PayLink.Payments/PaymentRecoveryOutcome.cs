namespace PayLink.Payments;

public enum PaymentRecoveryOutcomeKind
{
    /// <summary>The payment was not due or another worker owns it.</summary>
    NotClaimed,

    /// <summary>The claim was lost before a change could be saved.</summary>
    OwnershipLost,

    /// <summary>The payment remains Unknown and is scheduled for a later query.</summary>
    RemainedUnknown,

    /// <summary>The biller confirmed success and the payment is Completed.</summary>
    Completed,

    /// <summary>The biller confirmed failure and the hold was released.</summary>
    Refunded,

    /// <summary>The payment is Failed and another release attempt is scheduled.</summary>
    RefundPending,

    /// <summary>The payment is Failed and automatic release retries are exhausted.</summary>
    ManualInterventionRequired
}

public sealed record PaymentRecoveryOutcome(
    Guid PaymentId,
    PaymentRecoveryOutcomeKind Kind,
    PaymentStatus? Status,
    string? Reason = null);