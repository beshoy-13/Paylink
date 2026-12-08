using PayLink.SharedKernel;

namespace PayLink.Accounts;

public class LedgerEntry
{
    public Money Amount { get; }
    public LedgerEntryType EntryType { get; }

    public LedgerEntry(Money amount, LedgerEntryType entryType)
    {
        Amount = amount;
        EntryType = entryType;
    }

}