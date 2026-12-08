using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal static class BalanceCalculator
{

    public static WalletBalances Calculate(IEnumerable<LedgerEntry> entries)
    {
        var available = Money.Zero;
        var held = Money.Zero;
        
        foreach(var entry in entries)
        {
            var effect = BalanceEffect.EffectOf(entry.EntryType);
            available += entry.Amount * effect.Available;
            held += entry.Amount * effect.Held;
           
        }
        return new WalletBalances(available, held);
    }
}