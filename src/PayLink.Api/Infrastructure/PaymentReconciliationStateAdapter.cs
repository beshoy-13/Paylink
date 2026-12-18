using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using PayLink.Fees;
using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.Reconciliation;
using PayLink.SharedKernel.Auditing;
using PayLink.SharedKernel.Events;

namespace PayLink.Api.Infrastructure;

internal sealed class PaymentReconciliationStateAdapter(
    PayLinkDbContext db,
    IPaymentStore paymentStore,
    IAuditLogger audit,
    TimeProvider time,
    IFeeCalculation fees,
    IWalletOperations wallet,
    IEventPublisher events) : IPaymentReconciliationStatePort
{
    public async Task<bool> TryResolveUnknownPaymentAsync(
        Guid paymentId, Guid reconciliationRunId,
        ReconciliationPaymentStatus resolvedStatus,
        CancellationToken cancellationToken = default)
    {
        Payment? payment = await db.Set<Payment>()
            .SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);

        if (payment is null || payment.Status != PaymentStatus.Unknown)
            return false;

        return resolvedStatus switch
        {
            ReconciliationPaymentStatus.Completed => await CompleteAsync(payment, reconciliationRunId, cancellationToken),
            ReconciliationPaymentStatus.Failed => await FailAsync(payment, reconciliationRunId, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(resolvedStatus))
        };
    }

    private async Task<bool> CompleteAsync(Payment payment, Guid runId, CancellationToken ct)
    {
        // Money first: turn the hold into the final charge (fee income + commission).
        WalletResult result = await new PaymentSettlementService(fees, wallet).CompleteHoldAsync(payment);
        if (!result.Succeeded)
            return false; // stays Unknown, nothing half-done

        payment.TransitionTo(PaymentStatus.Completed);
        Record(payment, runId, PaymentStatus.Unknown, PaymentStatus.Completed);
        await Publish(new PaymentCompletedIntegrationEvent(
            payment.Id, payment.AccountId, Ref(payment),
            payment.Amount.Amount, payment.FeeAmount.Amount, payment.TotalAmount.Amount,
            time.GetUtcNow()));
        await paymentStore.SaveAsync(payment, ct); // this save also flushes the outbox
        return true;
    }

    private async Task<bool> FailAsync(Payment payment, Guid runId, CancellationToken ct)
    {
        payment.TransitionTo(PaymentStatus.Failed, "Not found in the biller settlement file.");
        Record(payment, runId, PaymentStatus.Unknown, PaymentStatus.Failed);
        await paymentStore.SaveAsync(payment, ct);

        // Failed -> Refunded: release the hold now (recovery retries if this fails).
        WalletResult release = await wallet.ReleaseHoldAsync(payment.Id);
        if (!release.Succeeded)
            return true; // already Failed; recovery job finishes the refund

        payment.TransitionTo(PaymentStatus.Refunded);
        await Publish(new PaymentRefundedIntegrationEvent(
            payment.Id, payment.AccountId, Ref(payment),
            payment.TotalAmount.Amount,
            payment.FailureReason ?? "The payment could not be completed.",
            time.GetUtcNow()));
        await paymentStore.SaveAsync(payment, ct);
        return true;
    }

    private void Record(Payment p, Guid runId, PaymentStatus from, PaymentStatus to) =>
        audit.Record(new AuditEvent(Guid.NewGuid(), null, "PaymentStatusChanged", "Payment", p.Id,
            JsonSerializer.Serialize(new
            {
                reconciliationRunId = runId,
                p.BillerReference,
                previousStatus = from.ToString(),
                resultingStatus = to.ToString()
            }), time.GetUtcNow()));

    private async Task Publish<T>(T e) where T : class
    {
        try { await events.PublishAsync(e, CancellationToken.None); }
        catch { /* the payment state still saves; same rule as the orchestrator */ }
    }

    private static string Ref(Payment p) => p.BillerReference ?? p.Id.ToString("N");
}