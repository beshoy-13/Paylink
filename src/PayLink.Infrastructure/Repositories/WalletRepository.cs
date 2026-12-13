using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Repositories;

internal sealed class WalletRepository : IWalletRepository
{
    private readonly PayLinkDbContext _db;

    public WalletRepository(PayLinkDbContext db)
    {
        _db = db;
    }

    public Task<bool> WalletExistsAsync(Guid walletId)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId)
        => throw new NotImplementedException();
}