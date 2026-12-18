using Microsoft.EntityFrameworkCore;

using Npgsql;

using PayLink.BillerIntegration;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Repositories;

internal sealed class EfBillerCallbackStore(PayLinkDbContext db, TimeProvider clock) : IBillerCallbackStore
{
    public async Task<bool> TryRecordAsync(
        Guid billerIntegrationId,
        string externalEventId,
        string paymentReference,
        CancellationToken cancellationToken = default)
    {
        BillerCallbackEvent entry = new()
        {
            Id = Guid.NewGuid(),
            BillerIntegrationId = billerIntegrationId,
            ExternalEventId = externalEventId,
            PaymentReference = paymentReference,
            ReceivedAt = clock.GetUtcNow()
        };

        db.Set<BillerCallbackEvent>().Add(entry);

        try
        {
            await db.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(entry).State = EntityState.Detached;

            return false;
        }
    }

    public async Task ForgetAsync(
        Guid billerIntegrationId,
        string externalEventId,
        CancellationToken cancellationToken = default) =>
        await db.Set<BillerCallbackEvent>()
            .Where(e => e.BillerIntegrationId == billerIntegrationId && e.ExternalEventId == externalEventId)
            .ExecuteDeleteAsync(cancellationToken);
}