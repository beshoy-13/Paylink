using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal enum HoldStatus { Held, Released, Completed }

internal sealed class Hold
{
    private Hold() { }

    public Hold(Guid walletId, Guid paymentId, Money amount, DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        WalletId = walletId;
        PaymentId = paymentId;
        Amount = amount;
        Status = HoldStatus.Held;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Money Amount { get; private set; }
    public HoldStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }


    public void MarkReleased(DateTimeOffset at) { Status = HoldStatus.Released; ResolvedAt = at; }
    public void MarkCompleted(DateTimeOffset at) { Status = HoldStatus.Completed; ResolvedAt = at; }
}