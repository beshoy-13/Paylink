using Microsoft.EntityFrameworkCore;

using Npgsql;

using PayLink.Payments;

namespace PayLink.Infrastructure.Persistence.Repositories;

/// <summary>
/// Database adapter for <see cref="IPaymentIdempotencyStore"/>.
/// Uniqueness is enforced by the (AccountId, Key) primary key in PostgreSQL,
/// so concurrent requests in different processes cannot both win.
/// </summary>
public sealed class EfPaymentIdempotencyStore : IPaymentIdempotencyStore
{
    private readonly PayLinkDbContext _dbContext;

    public EfPaymentIdempotencyStore(PayLinkDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<PaymentIdempotency?> FindAsync(
        Guid accountId,
        string key,
        CancellationToken cancellationToken = default) =>
        await _dbContext
            .Set<PaymentIdempotency>()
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

        _dbContext.Set<PaymentIdempotency>().Add(entry);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Another caller claimed the key first. Remove the whole graph so
            // that the losing payment is never written by a later save.
            _dbContext.Entry(entry).State = EntityState.Detached;
            _dbContext.Entry(entry.Payment).State = EntityState.Detached;
            return false;
        }
    }

    public async Task CompleteAsync(
        Guid accountId,
        string key,
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var entry = await _dbContext
            .Set<PaymentIdempotency>()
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
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        };
}