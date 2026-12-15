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
}