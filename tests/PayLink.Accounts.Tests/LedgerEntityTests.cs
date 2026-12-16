using PayLink.SharedKernel;

namespace PayLink.Accounts.Tests;

public class LedgerEntityTests
{
    [Fact]
    public void LedgerEntry_ZeroAmount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new LedgerEntry(Guid.NewGuid(), Money.Zero, LedgerEntryType.TopUp, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void LedgerEntry_TwoSourceIds_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new LedgerEntry(Guid.NewGuid(), Money.Of(10m), LedgerEntryType.Hold,
                DateTimeOffset.UtcNow, Guid.NewGuid(), Guid.NewGuid()));
    }
}