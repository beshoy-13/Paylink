using PayLink.SharedKernel;

namespace PayLink.Accounts;

//The two balances of a wallet, both computed from the ledger.
public record WalletBalances(Money AvailableBalance, Money HeldBalance);