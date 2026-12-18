using PayLink.SharedKernel;

namespace PayLink.Payments;

public sealed class Payment
{
    private PaymentState _state = InitiatedPaymentState.Instance;

    // Used only by the persistence layer to rehydrate an existing payment.
    private Payment()
    {
    }

    public Payment(
        Guid id,
        Guid accountId,
        Guid? agentAccountId,
        Guid billerServiceId,
        Money amount,
        Money feeAmount,
        Money totalAmount,
        DateTimeOffset createdAt,
        string? billerReference = null)
    {
        Id = id;
        AccountId = accountId;
        AgentAccountId = agentAccountId;
        BillerServiceId = billerServiceId;
        Amount = amount;
        FeeAmount = feeAmount;
        TotalAmount = totalAmount;
        CreatedAt = createdAt;
        BillerReference = billerReference;
    }

    public Guid Id { get; }
    public Guid AccountId { get; }
    public Guid? AgentAccountId { get; }

    // Maps to PostgreSQL's xmin system column. EF Core treats it as a row
    // version concurrency token; it is provided by the database on every update.
    public uint Version { get; private set; }
    public Guid BillerServiceId { get; }
    public Money Amount { get; }
    public Money FeeAmount { get; }
    public Money TotalAmount { get; }
    public PaymentStatus Status => _state.Status;
    public string? BillerReference { get; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? CompletedAt { get; private set; }

    // Durable recovery progress. A payment is eligible when it is Unknown or
    // Failed, has a due NextRecoveryAt, and no active lease.
    public DateTimeOffset? UnknownAt { get; private set; }
    public int RecoveryAttempts { get; private set; }
    public int ReleaseAttempts { get; private set; }
    public DateTimeOffset? NextRecoveryAt { get; private set; }
    public Guid? RecoveryClaimToken { get; private set; }
    public string? RecoveryClaimedBy { get; private set; }
    public DateTimeOffset? RecoveryLeaseExpiresAt { get; private set; }

    public void TransitionTo(PaymentStatus nextStatus, string? failureReason = null)
    {
        TransitionTo(nextStatus, failureReason, DateTimeOffset.UtcNow);
    }

    internal void TransitionTo(
        PaymentStatus nextStatus,
        string? failureReason,
        DateTimeOffset now)
    {
        var nextState = _state.TransitionTo(nextStatus);
        _state = nextState;

        if (nextStatus is PaymentStatus.Rejected or PaymentStatus.Failed)
        {
            // Keep the original reason on replays/retries; do not store raw
            // exception details or sensitive data here.
            FailureReason ??= NormalizeFailureReason(failureReason);
        }

        if (nextStatus == PaymentStatus.Unknown)
        {
            UnknownAt ??= now;
            RecoveryAttempts = 0;
            NextRecoveryAt = UnknownAt.Value + PaymentRecoverySchedule.RetryOffsets[0];
            ReleaseRecoveryClaim();
        }
        else if (nextStatus == PaymentStatus.Failed)
        {
            ReleaseAttempts = 0;
            NextRecoveryAt = now + PaymentRecoverySchedule.RefundRetryDelay;
        }
        else if (nextStatus is PaymentStatus.Completed or PaymentStatus.Refunded or PaymentStatus.Rejected)
        {
            ClearRecoveryState();
        }

        if (nextStatus == PaymentStatus.Completed)
        {
            CompletedAt = now;
        }
    }

    internal bool IsEligibleForRecovery(DateTimeOffset now) =>
        NextRecoveryAt is not null &&
        NextRecoveryAt <= now &&
        Status is PaymentStatus.Unknown or PaymentStatus.Failed &&
        (RecoveryLeaseExpiresAt is null || RecoveryLeaseExpiresAt <= now);

    internal bool ClaimRecovery(
        Guid claimToken,
        string ownerId,
        DateTimeOffset now,
        TimeSpan leaseDuration)
    {
        if (claimToken == Guid.Empty || leaseDuration <= TimeSpan.Zero)
        {
            return false;
        }

        if (!IsEligibleForRecovery(now))
        {
            return false;
        }

        RecoveryClaimToken = claimToken;
        RecoveryClaimedBy = ownerId;
        RecoveryLeaseExpiresAt = now + leaseDuration;
        return true;
    }

    internal bool OwnsRecoveryClaim(Guid claimToken, DateTimeOffset now) =>
        claimToken != Guid.Empty &&
        RecoveryClaimToken == claimToken &&
        RecoveryLeaseExpiresAt is not null &&
        RecoveryLeaseExpiresAt > now;

    internal void RenewRecoveryClaim(Guid claimToken, DateTimeOffset now, TimeSpan leaseDuration)
    {
        if (RecoveryClaimToken != claimToken || claimToken == Guid.Empty)
        {
            throw new InvalidOperationException("The payment is not owned by this recovery claim.");
        }

        RecoveryLeaseExpiresAt = now + leaseDuration;
    }

    internal void RecordInconclusiveRecovery(DateTimeOffset now)
    {
        UnknownAt ??= now;
        RecoveryAttempts++;

        NextRecoveryAt = RecoveryAttempts < PaymentRecoverySchedule.RetryOffsets.Length
            ? UnknownAt.Value + PaymentRecoverySchedule.RetryOffsets[RecoveryAttempts]
            : null;

        ReleaseRecoveryClaim();
    }

    /// <summary>
    /// Records one failed hold-release attempt for a Failed payment. Returns
    /// true when another automatic attempt is scheduled. When the limit is
    /// reached the payment stays Failed with no next retry time so it remains
    /// visible for manual intervention.
    /// </summary>
    internal bool ScheduleReleaseRetry(DateTimeOffset now, TimeSpan delay, int maxAttempts)
    {
        if (Status != PaymentStatus.Failed)
        {
            return false;
        }

        ReleaseAttempts++;
        if (ReleaseAttempts >= maxAttempts)
        {
            NextRecoveryAt = null;
            return false;
        }

        NextRecoveryAt = now + delay;
        return true;
    }

    internal void ReleaseRecoveryClaim()
    {
        RecoveryClaimToken = null;
        RecoveryClaimedBy = null;
        RecoveryLeaseExpiresAt = null;
    }

    private void ClearRecoveryState()
    {
        NextRecoveryAt = null;
        ReleaseRecoveryClaim();
    }

    private static string? NormalizeFailureReason(string? reason)
    {
        if (string.IsNullOrEmpty(reason))
        {
            return reason;
        }

        const int maxLength = 500;
        return reason.Length <= maxLength ? reason : reason[..maxLength];
    }
}