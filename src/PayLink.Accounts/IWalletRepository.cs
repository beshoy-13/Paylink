namespace PayLink.Accounts;

internal interface IWalletRepository
{
    Task<bool> WalletExistsAsync(Guid walletId);
    Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId);
    Task<Hold?> GetHoldByPaymentIdAsync(Guid paymentId);
    void AddHold(Hold hold);
    void AddEntry(LedgerEntry entry);
    Task SaveChangesAsync();
    Task<Guid?> GetWalletIdByAccountIdAsync(Guid accountId);
    Task<Guid?> GetSystemWalletIdAsync();
    Task<Wallet?> GetWalletAsync(Guid walletId);
    Task<bool> TrySaveAsync();   // (for hard case 4) true = saved, false = conflict, try again
    Task<TopUp?> GetTopUpAsync(Guid topUpId);
    void AddTopUp(TopUp topUp);
    Task<WalletOwner?> GetWalletOwnerAsync(Guid walletId);
}