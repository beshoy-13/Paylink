using PayLink.SharedKernel;

namespace PayLink.Accounts;

public class LedgerEntry
{
    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public Guid? TopUpId { get; private set; }
    public Guid? PaymentId { get; private set; }
    public Guid? RefundRequestId { get; private set; }
    public Money Amount { get; private set; }
    public LedgerEntryType EntryType { get; private set; }
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private LedgerEntry() {}
    public LedgerEntry( 
        Guid walletId,  
        Money amount, 
        LedgerEntryType entryType,
        DateTimeOffset createdAt,
        Guid? topUpId = null, 
        Guid? paymentId = null, 
        Guid? refundRequestId = null,
        string? description = null)
    {
        Id = Guid.NewGuid();
        WalletId = walletId;
        Amount = amount;
        EntryType = entryType;
        CreatedAt = createdAt;
        TopUpId = topUpId;
        PaymentId = paymentId;
        RefundRequestId = refundRequestId;
        Description = description;
    }

}