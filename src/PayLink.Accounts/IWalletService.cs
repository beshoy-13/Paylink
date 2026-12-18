// PayLink.Accounts/IWalletService.cs
using PayLink.SharedKernel;

namespace PayLink.Accounts;

public sealed record LedgerEntryView(
    Guid Id, LedgerEntryType Type, Money Amount,
    DateTimeOffset CreatedAtUtc, string? Description);

public interface IWalletService
{
    Task<Result<WalletBalances>> GetBalancesAsync(Guid accountId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<LedgerEntryView>>> GetHistoryAsync(
        Guid accountId, int page, int pageSize, CancellationToken ct = default);
}