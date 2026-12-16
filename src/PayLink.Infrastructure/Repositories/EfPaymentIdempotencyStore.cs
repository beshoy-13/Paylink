using Microsoft.EntityFrameworkCore;

using Npgsql;

using PayLink.Infrastructure.Persistence;
using PayLink.Payments;

namespace PayLink.Infrastructure.Repositories;

public sealed class EfPaymentIdempotencyStore : IPaymentIdempotencyStore
{
    private const string DuplicateKeyConstraint = "PK_payment_idempotency";

    private readonly PayLinkDbContext _db;

    public EfPaymentIdempotencyStore(PayLinkDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async Task<PaymentIdempotency?> FindAsync(
        Guid accountId,
        string key,
        CancellationToken cancellationToken = default)
        => await _db.Set<PaymentIdempotency>()
                    .AsNoTracking()
                    .Include(x => x.Payment)
                    .SingleOrDefaultAsync(
                        x => x.AccountId == accountId && x.Key == key,
                        cancellationToken);

    public async Task<bool> TryStartAsync(
        PaymentIdempotency entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        _db.Set<PaymentIdempotency>().Add(entry);

        try
        {
            // The entry and its payment are saved in one implicit transaction.
            // If another caller owns (AccountId, Key), PostgreSQL rejects the
            // insert and the whole transaction, including the payment, is
            // rolled back.
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception)
            when (IsDuplicateIdempotencyKey(exception))
        {
            // The losing caller must not leave its rejected graph tracked: a
            // later SaveChanges would otherwise retry the same insert.
            _db.Entry(entry).State = EntityState.Detached;

            var payment = _db.Entry(entry.Payment);
            if (payment.State == EntityState.Added)
            {
                payment.State = EntityState.Detached;
            }

            return false;
        }
    }

    public async Task CompleteAsync(
        Guid accountId,
        string key,
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var entry = await _db.Set<PaymentIdempotency>()
                            .SingleOrDefaultAsync(
                                x => x.AccountId == accountId && x.Key == key,
                                cancellationToken)
            ?? throw new InvalidOperationException(
                "No idempotency entry was found for the completed payment.");

        if (entry.PaymentId != paymentId)
        {
            throw new InvalidOperationException(
                "The idempotency entry is linked to a different payment.");
        }

        entry.MarkCompleted();
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsDuplicateIdempotencyKey(DbUpdateException exception)
        => exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: DuplicateKeyConstraint
        };
}