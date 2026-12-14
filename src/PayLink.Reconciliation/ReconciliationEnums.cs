namespace PayLink.Reconciliation;

public enum SettlementFileStatus
{
    Received,
    Processed,
    Failed
}

public enum ReconciliationRunStatus
{
    Running,
    Completed,
    Failed
}

public enum ReconciliationMatchStatus
{
    Matched,
    FailedInPayLink,
    UnknownResolvedCompleted,
    UnknownResolvedFailed,
    MissingInSettlement,
    AmountMismatch,
    UnknownToPayLink
}

public enum ReconciliationPaymentStatus
{
    Completed,
    Unknown,
    Failed,
    Refunded
}