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
    public Guid BillerServiceId { get; }
    public Money Amount { get; }
    public Money FeeAmount { get; }
    public Money TotalAmount { get; }
    public PaymentStatus Status => _state.Status;
    public string? BillerReference { get; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public void TransitionTo(PaymentStatus nextStatus, string? failureReason = null)
    {
        var nextState = _state.TransitionTo(nextStatus);
        _state = nextState;

        if (nextStatus is PaymentStatus.Rejected or PaymentStatus.Failed)
        {
            // Keep the original reason on replays/retries; do not store raw
            // exception details or sensitive data here.
            FailureReason ??= NormalizeFailureReason(failureReason);
        }

        if (nextStatus == PaymentStatus.Completed)
        {
            CompletedAt = DateTimeOffset.UtcNow;
        }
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