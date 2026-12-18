using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal sealed class WalletQueryService(
    IWalletRepository repository,
    IWalletOperations wallet) : IWalletService
{
    public async Task<Result<WalletBalances>> GetBalancesAsync(Guid accountId, CancellationToken ct = default)
    {
        Guid? walletId = await repository.GetWalletIdByAccountIdAsync(accountId);
        if (walletId is null)
            return Result.Fail<WalletBalances>("account.not_found", "The account was not found.");

        var balances = await wallet.GetBalancesAsync(walletId.Value);
        return balances is null
            ? Result.Fail<WalletBalances>("account.not_found", "The wallet was not found.")
            : Result.Ok(balances);
    }

    public async Task<Result<IReadOnlyList<LedgerEntryView>>> GetHistoryAsync(
        Guid accountId, int page, int pageSize, CancellationToken ct = default)
    {
        Guid? walletId = await repository.GetWalletIdByAccountIdAsync(accountId);
        if (walletId is null)
            return Result.Fail<IReadOnlyList<LedgerEntryView>>("account.not_found", "The account was not found.");

        var entries = await repository.GetEntriesAsync(walletId.Value);

        // Pages in memory. Fine for now; later add a Skip/Take query to the repository.
        IReadOnlyList<LedgerEntryView> view = entries
            .OrderByDescending(e => e.CreatedAt)                      // CHECK property name
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new LedgerEntryView(
                e.Id, e.EntryType, e.Amount, e.CreatedAt, e.EntryType.ToString()))   // CHECK names
            .ToList();

        return Result.Ok(view);
    }
}