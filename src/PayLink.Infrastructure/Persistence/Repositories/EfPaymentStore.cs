using Microsoft.EntityFrameworkCore;

using PayLink.Payments;

namespace PayLink.Infrastructure.Persistence.Repositories;

/// <summary>Database adapter for <see cref="IPaymentStore"/>.</summary>
public sealed class EfPaymentStore : IPaymentStore
{
    private readonly PayLinkDbContext _dbContext;

    public EfPaymentStore(PayLinkDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task SaveAsync(
        Payment payment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        _dbContext.Update(payment);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<Payment?> FindAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default) =>
        _dbContext
            .Set<Payment>()
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
}