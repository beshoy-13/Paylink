using PayLink.SharedKernel;

namespace PayLink.Payments;

public sealed class Payment
{
    private PaymentState _state = InitiatedPaymentState.Instance;

    // Constructor for the persistence layer. Fields are set from the database.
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
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public void TransitionTo(PaymentStatus nextStatus)
    {
        var nextState = _state.TransitionTo(nextStatus);
        _state = nextState;

        if (nextStatus == PaymentStatus.Completed)
        {
            CompletedAt = DateTimeOffset.UtcNow;
        }
    }
}