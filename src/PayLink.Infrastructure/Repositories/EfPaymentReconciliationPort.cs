using Microsoft.EntityFrameworkCore;

using PayLink.Catalog;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Repositories;

internal sealed class EfPaymentReconciliationPort(
    PayLinkDbContext db,
    BillerCatalog catalog,
    TimeZoneInfo? businessZone = null) : IPaymentReconciliationPort
{
    // Settlement files are per Cairo business day, the same day the fraud daily limit uses.
    private readonly TimeZoneInfo _zone = businessZone ?? TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    public async Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
        Guid billerId,
        DateOnly settlementDate,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset start = new(TimeZoneInfo.ConvertTimeToUtc(
            settlementDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), _zone));
        DateTimeOffset end = new(TimeZoneInfo.ConvertTimeToUtc(
            settlementDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), _zone));

        List<Payment> payments = await db.Set<Payment>()
            .AsNoTracking()
            .Where(payment => payment.CreatedAt >= start && payment.CreatedAt < end)
            .ToListAsync(cancellationToken);

        return payments
            .Where(payment => catalog.Find(payment.BillerServiceId)?.Biller.Id == billerId)
            .Select(payment => new ReconcilablePayment(
                payment.Id,
                payment.AccountId,
                payment.BillerReference ?? payment.Id.ToString("N"),
                payment.Amount,
                MapStatus(payment.Status)))
            .ToList();
    }

    private static ReconciliationPaymentStatus MapStatus(PaymentStatus status) =>
        status switch
        {
            PaymentStatus.Completed => ReconciliationPaymentStatus.Completed,
            PaymentStatus.Failed or PaymentStatus.Rejected => ReconciliationPaymentStatus.Failed,
            PaymentStatus.Refunded => ReconciliationPaymentStatus.Refunded,
            _ => ReconciliationPaymentStatus.Unknown
        };
}