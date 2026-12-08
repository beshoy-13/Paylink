namespace PayLink.Accounts;

public enum LedgerEntryType
{
    TopUp,
    AgentCashDebit,
    Hold,
    Release,
    FinalCharge,
    FeeIncome,
    Commission
}
