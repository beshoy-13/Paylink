namespace PayLink.Accounts;

using PayLink.SharedKernel;

internal interface IWalletRepository
{
    Task<bool> WalletExistsAsync(Guid walletId);
    Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId);
    Task<Guid?> FindWalletIdByAccountAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total, CancellationToken cancellationToken = default);
    Task<WalletResult> ReleaseHoldAsync(Guid paymentId, CancellationToken cancellationToken = default);
    Task<WalletResult> CompleteHoldAsync(
        Guid paymentId,
        Money billAmount,
        Money fee,
        Money commission,
        Guid? agentAccountId,
        CancellationToken cancellationToken = default);
    Task<WalletResult> TopUpAsync(
        Guid topUpId,
        Guid walletId,
        Money amount,
        TopUpMethod method,
        Guid? agentAccountId,
        string? reference,
        CancellationToken cancellationToken = default);
}