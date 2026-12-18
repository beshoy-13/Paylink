using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.Payments;

namespace PayLink.Infrastructure.Repositories;

/// <summary>Database adapter for <see cref="IPaymentStore"/> and <see cref="IPaymentRecoveryStore"/>.</summary>
public sealed class EfPaymentStore : IPaymentStore, IPaymentRecoveryStore, IPaymentQuery
{
    private readonly PayLinkDbContext _db;

    public EfPaymentStore(PayLinkDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task<bool> SaveAsync(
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

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrency/ownership conflict means this update did not happen.
            _db.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<Payment?> FindByIdAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default) =>
        await _db.Set<Payment>()
            .AsNoTracking()
            .SingleOrDefaultAsync(payment => payment.Id == paymentId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> FindDueRecoveryIdsAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return [];
        }

        return await _db.Database
            .SqlQuery<Guid>($"""
                SELECT "Id" AS "Value"
                FROM payments
                WHERE "NextRecoveryAt" IS NOT NULL
                  AND "NextRecoveryAt" <= {now}
                  AND "Status" IN ('Unknown', 'Failed')
                  AND ("RecoveryLeaseExpiresAt" IS NULL OR "RecoveryLeaseExpiresAt" <= {now})
                ORDER BY "NextRecoveryAt"
                LIMIT {limit}
                """)
            .ToListAsync(cancellationToken);
    }

    public async Task<Payment?> TryClaimForRecoveryAsync(
        Guid paymentId,
        Guid claimToken,
        string ownerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);

        // Start from a clean tracker so the row is read from the database,
        // not from an earlier recovery step in the same scope.
        _db.ChangeTracker.Clear();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // Lock the row during the short claim step. The biller call and wallet
        // call happen later, outside this transaction, protected by the lease
        // and the claim token concurrency check on every save.
        List<Payment> payments = await _db.Set<Payment>()
            .FromSqlInterpolated($"""
                SELECT *, xmin
                FROM payments
                WHERE "Id" = {paymentId}
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        Payment? payment = payments.SingleOrDefault();

        if (payment is null ||
            !payment.ClaimRecovery(claimToken, ownerId, now, leaseDuration))
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return payment;
    }

    public async Task<bool> SaveRecoveryAsync(
        Payment payment,
        Guid claimToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        if (claimToken == Guid.Empty ||
            _db.Entry(payment).State == EntityState.Detached)
        {
            // Detach any staged outbox message so it cannot leak into a later
            // SaveChanges in the same scope.
            _db.ChangeTracker.Clear();
            return false;
        }

        try
        {
            // RecoveryClaimToken is a concurrency token. If another worker took
            // over after the lease expired, the UPDATE matches no row and this
            // worker cannot change the payment.
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            return false;
        }
    }
}