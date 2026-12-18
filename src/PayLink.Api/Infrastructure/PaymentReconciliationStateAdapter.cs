using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Api.Infrastructure;

internal sealed class PaymentReconciliationStateAdapter(
    PayLinkDbContext db,
    IPaymentStore paymentStore,
    IAuditLogger audit,
    TimeProvider time) : IPaymentReconciliationStatePort
{
    public async Task<bool> TryResolveUnknownPaymentAsync(
        Guid paymentId,
        Guid reconciliationRunId,
        ReconciliationPaymentStatus resolvedStatus,
        CancellationToken cancellationToken = default)
    {
        Payment? payment = await db.Set<Payment>()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);

        if (payment is null || payment.Status != PaymentStatus.Unknown)
        {
            return false;
        }

        PaymentStatus nextStatus = resolvedStatus switch
        {
            ReconciliationPaymentStatus.Completed => PaymentStatus.Completed,
            ReconciliationPaymentStatus.Failed => PaymentStatus.Failed,
            _ => throw new ArgumentOutOfRangeException(
                nameof(resolvedStatus), resolvedStatus, "Only Completed or Failed can resolve an Unknown payment.")
        };

        PaymentStatus previousStatus = payment.Status;
        payment.TransitionTo(nextStatus);
        audit.Record(new AuditEvent(
            Guid.NewGuid(),
            actorAccountId: null,
            "PaymentStatusChanged",
            "Payment",
            payment.Id,
            JsonSerializer.Serialize(new
            {
                reconciliationRunId,
                payment.BillerReference,
                previousStatus = previousStatus.ToString(),
                resultingStatus = nextStatus.ToString()
            }),
            time.GetUtcNow()));
        await paymentStore.SaveAsync(payment, cancellationToken);
        return true;
    }
}