namespace PayLink.Accounts;

internal interface IWalletRepository
{
    Task<bool> WalletExistsAsync(Guid walletId);
    Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId);
}