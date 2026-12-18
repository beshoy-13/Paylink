using Microsoft.EntityFrameworkCore;

using PayLink.Catalog;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Repositories;

internal sealed class EfPaymentReconciliationPort(
    PayLinkDbContext db,
    BillerCatalog catalog) : IPaymentReconciliationPort
{
    public async Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
        Guid billerId,
        DateOnly settlementDate,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset start = new(
            settlementDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        DateTimeOffset end = new(
            settlementDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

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