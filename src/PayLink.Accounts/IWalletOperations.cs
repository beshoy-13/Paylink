using PayLink.SharedKernel;

namespace PayLink.Accounts;

public interface IWalletOperations
{
    // Returns the available and held balances, both computed from the ledger.
    // Return null when the wallet does not exist
    Task<WalletBalances?> GetBalancesAsync(Guid walletId);

    // Moves total (bill + fee) from available to held.
    // Safe to repeat: the same paymentId never creates a second hold.
    Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total);

    // Moves the held amount back to available. Releases exactly once per paymentId.
    // Already released: Succeeded, and nothing is released twice.
    // Already completed: HoldAlreadyCompleted. No hold for this paymentId: HoldNotFound.
    Task<WalletResult> ReleaseHoldAsync(Guid paymentId);

    // Turns the hold into the final charge, credits fee income and, when an agent
    // is involved, the commission, all in one transaction. Exactly once per paymentId.
    // Already completed: Succeeded, and nothing is posted twice.
    // Already released: HoldAlreadyReleased. No hold for this paymentId: HoldNotFound.
    Task<WalletResult> CompleteHoldAsync(
        Guid paymentId, Money billAmount, Money fee, Money commission, Guid? agentId);

    // Adds money to the wallet, exactly once per topUpId.
    // Same topUpId repeated: Succeeded, and the wallet is not credited twice.
    // Amount zero or negative: InvalidAmount.
    Task<WalletResult> TopUpAsync(
        Guid topUpId, Guid walletId, Money amount, TopUpMethod method, 
        Guid? agentId, string? reference);
}