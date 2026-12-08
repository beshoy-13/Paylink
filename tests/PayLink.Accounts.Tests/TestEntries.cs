using PayLink.Accounts;
using PayLink.SharedKernel;

namespace PayLink.Accounts.Tests;

internal static class TestEntries
{
    public static LedgerEntry Of(decimal amount, LedgerEntryType type) =>
        new(Guid.NewGuid(), Money.Of(amount), type, DateTimeOffset.UtcNow);
}