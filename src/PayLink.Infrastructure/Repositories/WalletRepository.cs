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
        => await _db.Set<LedgerEntry>()
                    .AsNoTracking()
                    .Where(e => e.WalletId == walletId)
                    .ToListAsync();

    public Task<Hold?> GetHoldByPaymentIdAsync(Guid paymentId)
        => _db.Set<Hold>().FirstOrDefaultAsync(h => h.PaymentId == paymentId);

    public void AddHold(Hold hold) => _db.Set<Hold>().Add(hold);

    public void AddEntry(LedgerEntry entry) => _db.Set<LedgerEntry>().Add(entry);

    public Task SaveChangesAsync() => _db.SaveChangesAsync();

    public Task<Guid?> GetWalletIdByAccountIdAsync(Guid accountId)
    => _db.Set<Wallet>().Where(w => w.AccountId == accountId)
          .Select(w => (Guid?)w.Id).FirstOrDefaultAsync();

    public Task<Guid?> GetSystemWalletIdAsync()
        => _db.Set<Wallet>()
            .Where(w => _db.Set<Account>().Any(a => a.Id == w.AccountId && a.Role == AccountRole.System))
            .Select(w => (Guid?)w.Id).FirstOrDefaultAsync();
}