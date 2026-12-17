using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using Npgsql;

using PayLink.Infrastructure.Persistence;
using PayLink.Notifications;

namespace PayLink.Infrastructure.Repositories;

public sealed class EfNotificationRepository(PayLinkDbContext db) : INotificationRepository
{
    private const string OutcomeUniqueConstraint = "UX_notifications_PaymentId_Template_Channel";

    public async Task<bool> TryAddAsync(
        Notification notification,
        CancellationToken cancellationToken = default)
    {
        db.Set<Notification>().Add(notification);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsDuplicateOutcome(exception))
        {
            db.Entry(notification).State = EntityState.Detached;
            return false;
        }
    }

    public async Task UpdateAsync(
        Notification notification,
        CancellationToken cancellationToken = default)
    {
        EntityEntry<Notification> entry = db.Entry(notification);
        if (entry.State == EntityState.Detached)
        {
            db.Set<Notification>().Update(notification);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Notification>> GetDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        await db.Set<Notification>()
            .Include(notification => notification.Attempts)
            .Where(notification =>
                notification.Status == NotificationStatus.Pending &&
                notification.NextAttemptAt <= now)
            .OrderBy(notification => notification.NextAttemptAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Notification>> GetByPaymentAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default) =>
        await db.Set<Notification>()
            .Include(notification => notification.Attempts)
            .Where(notification => notification.PaymentId == paymentId)
            .OrderBy(notification => notification.CreatedAt)
            .ToListAsync(cancellationToken);

    private static bool IsDuplicateOutcome(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: OutcomeUniqueConstraint
        };
}
