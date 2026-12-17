using Microsoft.EntityFrameworkCore;

using Npgsql;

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

    public Task<Wallet?> GetWalletAsync(Guid walletId)
    => _db.Set<Wallet>().FirstOrDefaultAsync(w => w.Id == walletId);

    public async Task<bool> TrySaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();      // forget the failed attempt's objects
            return false;
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _db.ChangeTracker.Clear();
            return false;                    // same payment raced us; the retry will see its hold
        }
    }

    public Task<TopUp?> GetTopUpAsync(Guid topUpId)
        => _db.Set<TopUp>().SingleOrDefaultAsync(t => t.Id == topUpId);

    public void AddTopUp(TopUp topUp)
        => _db.Set<TopUp>().Add(topUp);

    public Task<WalletOwner?> GetWalletOwnerAsync(Guid walletId)
        => (from w in _db.Set<Wallet>()
            join a in _db.Set<Account>() on w.AccountId equals a.Id
            where w.Id == walletId
            select new WalletOwner(a.Id, a.Role == AccountRole.Agent, a.Status == AccountStatus.Blocked))
            .SingleOrDefaultAsync();
}