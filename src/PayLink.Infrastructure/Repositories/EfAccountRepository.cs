using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Repositories;

internal sealed class EfAccountRepository : IAccountRepository
{
    private readonly PayLinkDbContext _db;
    public EfAccountRepository(PayLinkDbContext db) => _db = db;

    public Task<Account?> FindAsync(Guid id, CancellationToken ct)
        => _db.Set<Account>().FirstOrDefaultAsync(a => a.Id == id, ct);

    public Task<Account?> FindByEmailAsync(string email, CancellationToken ct)
        => _db.Set<Account>().FirstOrDefaultAsync(a => a.Email == email, ct);

    public Task<bool> EmailOrPhoneExistsAsync(string email, string phoneNumber, CancellationToken ct)
        => _db.Set<Account>().AnyAsync(a => a.Email == email || a.PhoneNumber == phoneNumber, ct);

    public void Add(Account account, Wallet wallet)
    {
        _db.Set<Account>().Add(account);
        _db.Add(wallet);
    }

    public Task SaveChangesAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);
}