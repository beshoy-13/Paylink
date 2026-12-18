using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;

namespace PayLink.Infrastructure.Repositories;

/// <summary>Database adapter for <see cref="IWalletLocator"/>.</summary>
public sealed class EfWalletLocator : IWalletLocator
{
    private readonly PayLinkDbContext _db;

    public EfWalletLocator(PayLinkDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task<Guid?> FindWalletIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        await _db.Set<Wallet>()
            .Where(wallet => wallet.AccountId == accountId)
            .Select(wallet => (Guid?)wallet.Id)
            .FirstOrDefaultAsync(cancellationToken);
}