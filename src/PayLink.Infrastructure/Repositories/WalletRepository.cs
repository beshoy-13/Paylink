using Microsoft.EntityFrameworkCore;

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

    public async Task<bool> WalletExistsAsync(Guid walletId)
        => await _db.Set<Wallet>()
                    .AnyAsync(w => w.Id == walletId);

    public async Task<IReadOnlyList<LedgerEntry>> GetEntriesAsync(Guid walletId)
        =>  await _db.Set<LedgerEntry>()
                    .AsNoTracking()
                    .Where(e => e.WalletId == walletId)
                    .ToListAsync();
}