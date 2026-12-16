using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.Payments;

namespace PayLink.Infrastructure.Repositories;

/// <summary>Database adapter for <see cref="IPaymentStore"/>.</summary>
public sealed class EfPaymentStore : IPaymentStore
{
    private readonly PayLinkDbContext _db;

    public EfPaymentStore(PayLinkDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task SaveAsync(
        Payment payment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        // The idempotency store may already track the payment in this request.
        // Attach it only when a different context (or a replay) supplied a
        // detached instance.
        if (_db.Entry(payment).State == EntityState.Detached)
        {
            _db.Update(payment);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}