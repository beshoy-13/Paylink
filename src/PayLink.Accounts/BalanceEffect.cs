namespace PayLink.Accounts;

internal readonly record struct BalanceEffect(int Available, int Held)
{
    public static BalanceEffect EffectOf(LedgerEntryType type) => type switch
    {
        LedgerEntryType.TopUp => new(+1, 0),
        LedgerEntryType.AgentCashDebit => new(-1, 0),
        LedgerEntryType.Hold => new(-1, +1),
        LedgerEntryType.Release => new(+1, -1),
        LedgerEntryType.FinalCharge => new(0, -1),
        LedgerEntryType.FeeIncome => new(+1, 0),
        LedgerEntryType.Commission => new(+1, 0),

        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}
