using PayLink.SharedKernel;

namespace PayLink.Accounts;

public enum TopUpStatus { Completed, Failed }

public class TopUp
{
    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public Guid InitiatedByAccountId { get; private set; }
    public Money Amount { get; private set; }
    public TopUpMethod Method { get; private set; }
    public TopUpStatus Status { get; private set; }
    public string? ExternalReference { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    private TopUp() { }

    public TopUp(Guid id, Guid walletId, Guid initiatedByAccountId, Money amount,
        TopUpMethod method, TopUpStatus status, string? externalReference, DateTimeOffset now)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount), "Top-up amounts must be positive.");

        Id = id;
        WalletId = walletId;
        InitiatedByAccountId = initiatedByAccountId;
        Amount = amount;
        Method = method;
        Status = status;
        ExternalReference = externalReference;
        CreatedAt = now;
        CompletedAt = status == TopUpStatus.Completed ? now : null;
    }
}