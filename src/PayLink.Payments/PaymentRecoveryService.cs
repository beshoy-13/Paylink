using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Payments;

/// <summary>
/// Resolves Unknown payments by querying the original biller through its
/// adapter. Recovery rules live in the Payments module; persistence, wallet
/// operations and biller calls happen through ports.
/// </summary>
public sealed class PaymentRecoveryService
{
    private readonly IPaymentRecoveryStore _store;
    private readonly IBillerCatalog _catalog;
    private readonly IBillerAdapterFactory _billerAdapters;
    private readonly IWalletOperations _walletOperations;
    private readonly PaymentSettlementService _settlement;
    private readonly TimeProvider _time;
    private readonly PaymentProcessingOptions _processingOptions;
    private readonly PaymentRecoveryOptions _recoveryOptions;
    private readonly ILogger<PaymentRecoveryService> _logger;
    private readonly IEventPublisher? _eventPublisher;
    private readonly string _workerId;

    public PaymentRecoveryService(
        IPaymentRecoveryStore store,
        IBillerCatalog catalog,
        IBillerAdapterFactory billerAdapters,
        IWalletOperations walletOperations,
        IFeeCalculation feeCalculation,
        TimeProvider? timeProvider = null,
        PaymentProcessingOptions? processingOptions = null,
        PaymentRecoveryOptions? recoveryOptions = null,
        ILogger<PaymentRecoveryService>? logger = null,
        IEventPublisher? eventPublisher = null,
        string? workerId = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(billerAdapters);
        ArgumentNullException.ThrowIfNull(walletOperations);
        ArgumentNullException.ThrowIfNull(feeCalculation);

        _store = store;
        _catalog = catalog;
        _billerAdapters = billerAdapters;
        _walletOperations = walletOperations;
        _settlement = new PaymentSettlementService(feeCalculation, walletOperations);
        _time = timeProvider ?? TimeProvider.System;
        _processingOptions = processingOptions ?? new PaymentProcessingOptions();
        _recoveryOptions = recoveryOptions ?? new PaymentRecoveryOptions();
        _logger = logger ?? NullLogger<PaymentRecoveryService>.Instance;
        _eventPublisher = eventPublisher;
        _workerId = string.IsNullOrWhiteSpace(workerId)
            ? $"{Environment.MachineName}:{Guid.NewGuid():N}"
            : workerId;

        _recoveryOptions.Validate(_processingOptions);
    }

    /// <summary>Finds and processes payments whose persisted next retry is due.</summary>
    public async Task<int> RecoverDuePaymentsAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        IReadOnlyList<Guid> dueIds = await _store.FindDueRecoveryIdsAsync(
            now,
            _recoveryOptions.BatchSize,
            cancellationToken);

        var processed = 0;
        foreach (Guid paymentId in dueIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                PaymentRecoveryOutcome outcome = await RecoverPaymentAsync(
                    paymentId,
                    cancellationToken);

                if (outcome.Kind != PaymentRecoveryOutcomeKind.NotClaimed)
                {
                    processed++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancellation of the whole sweep must not be hidden.
                throw;
            }
            catch (Exception exception)
            {
                // One bad payment must not stop the rest of the batch.
                _logger.LogError(
                    exception,
                    "Payment recovery failed unexpectedly; continuing with the next due payment. PaymentId={PaymentId} WorkerId={WorkerId}",
                    paymentId,
                    _workerId);
            }
        }

        return processed;
    }

    /// <summary>Tries to claim and resolve one payment.</summary>
    public async Task<PaymentRecoveryOutcome> RecoverPaymentAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var claimToken = Guid.NewGuid();
        Payment? payment = await _store.TryClaimForRecoveryAsync(
            paymentId,
            claimToken,
            _workerId,
            now,
            _recoveryOptions.LeaseDuration,
            cancellationToken);

        if (payment is null)
        {
            return new PaymentRecoveryOutcome(
                paymentId,
                PaymentRecoveryOutcomeKind.NotClaimed,
                null);
        }

        // A Failed payment already received a conclusive failure result. Its
        // only remaining step is releasing the hold; do not query the biller
        // again.
        if (payment.Status == PaymentStatus.Failed)
        {
            return await CompleteRefundAsync(payment, claimToken);
        }

        if (payment.Status != PaymentStatus.Unknown)
        {
            return await ReleaseClaimAsync(
                payment,
                claimToken,
                PaymentRecoveryOutcomeKind.RemainedUnknown);
        }

        return await QueryAndResolveAsync(payment, claimToken, cancellationToken);
    }

    private async Task<PaymentRecoveryOutcome> QueryAndResolveAsync(
        Payment payment,
        Guid claimToken,
        CancellationToken cancellationToken)
    {
        BillerServiceInfo? service = await _catalog.FindServiceAsync(
            payment.BillerServiceId,
            cancellationToken);

        if (service is null)
        {
            _logger.LogWarning(
                "Unknown payment has no catalog service to resolve its biller. PaymentId={PaymentId} BillerServiceId={BillerServiceId}",
                payment.Id,
                payment.BillerServiceId);

            return await RemainUnknownAsync(
                payment,
                claimToken,
                "the biller service for the payment was not found.");
        }

        IBillerAdapter adapter;
        try
        {
            adapter = _billerAdapters.Create(service.BillerCode);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Biller adapter lookup failed during recovery. PaymentId={PaymentId} BillerCode={BillerCode}",
                payment.Id,
                service.BillerCode);

            return await RemainUnknownAsync(
                payment,
                claimToken,
                $"no biller adapter is configured for '{service.BillerCode}'.");
        }

        BillerPaymentResult result;
        using var timeout = new CancellationTokenSource(_processingOptions.BillerTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);

        try
        {
            result = await adapter.GetStatusAsync(
                payment.Id.ToString("N"),
                linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return await RemainUnknownAsync(
                payment,
                claimToken,
                "the biller status query timed out.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The whole sweep is stopping. Preserve normal cancellation.
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Biller status query failed. PaymentId={PaymentId} BillerCode={BillerCode}",
                payment.Id,
                service.BillerCode);

            return await RemainUnknownAsync(
                payment,
                claimToken,
                "the biller status query failed.");
        }

        return result.Status switch
        {
            BillerPaymentStatus.Succeeded =>
                await CompleteAfterSuccessAsync(payment, claimToken, result),

            BillerPaymentStatus.Refused =>
                await FailAndRefundAsync(payment, claimToken, result),

            // Processing, NOT_FOUND, timeout and unknown answers are not proof
            // of failure. Keep the hold and schedule another query.
            _ => await RemainUnknownAsync(
                payment,
                claimToken,
                result.Reason ?? "the biller status is not conclusive.")
        };
    }

    private async Task<PaymentRecoveryOutcome> CompleteAfterSuccessAsync(
        Payment payment,
        Guid claimToken,
        BillerPaymentResult result)
    {
        if (!await RenewClaimAsync(payment, claimToken))
        {
            return LostOwnership(payment);
        }

        WalletResult completion;
        try
        {
            completion = await _settlement.CompleteHoldAsync(payment);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Hold completion failed during recovery. PaymentId={PaymentId}",
                payment.Id);

            return await RemainUnknownAsync(
                payment,
                claimToken,
                "the biller confirmed the payment but the charge could not be completed.");
        }

        if (!completion.Succeeded)
        {
            _logger.LogWarning(
                "The biller confirmed success but the hold could not be completed. PaymentId={PaymentId} Failure={Failure}",
                payment.Id,
                completion.Failure);

            return await RemainUnknownAsync(
                payment,
                claimToken,
                $"the biller confirmed the payment but the charge could not be completed: {completion.Failure}.");
        }

        var now = _time.GetUtcNow();
        if (!payment.OwnsRecoveryClaim(claimToken, now))
        {
            return LostOwnership(payment);
        }

        payment.TransitionTo(
            PaymentStatus.Completed,
            failureReason: null,
            now: now);

        // Stage the integration event before the save so the payment state and
        // its outbox message are persisted in one transaction.
        await PublishEventAsync(new PaymentCompletedIntegrationEvent(
            payment.Id,
            payment.AccountId,
            GetReference(payment),
            payment.Amount.Amount,
            payment.FeeAmount.Amount,
            payment.TotalAmount.Amount,
            now));

        var saved = await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);

        if (!saved)
        {
            // The transition was not persisted; the staged completion event is
            // rolled back with the failed save.
            return LostOwnership(payment);
        }

        return new PaymentRecoveryOutcome(
            payment.Id,
            PaymentRecoveryOutcomeKind.Completed,
            payment.Status,
            result.Reason);
    }

    private async Task<PaymentRecoveryOutcome> FailAndRefundAsync(
        Payment payment,
        Guid claimToken,
        BillerPaymentResult result)
    {
        var now = _time.GetUtcNow();
        if (!payment.OwnsRecoveryClaim(claimToken, now))
        {
            return LostOwnership(payment);
        }

        string reason = result.Reason ?? "the biller refused the payment.";

        // Persist Failed before touching the wallet so a release failure or a
        // crash leaves a recoverable state that does not need another biller
        // query.
        payment.TransitionTo(PaymentStatus.Failed, reason, now);
        var failedSaved = await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);

        if (!failedSaved)
        {
            return LostOwnership(payment);
        }

        return await CompleteRefundAsync(payment, claimToken);
    }

    private async Task<PaymentRecoveryOutcome> CompleteRefundAsync(
        Payment payment,
        Guid claimToken)
    {
        if (!await RenewClaimAsync(payment, claimToken))
        {
            return LostOwnership(payment);
        }

        WalletResult release;
        try
        {
            release = await _walletOperations.ReleaseHoldAsync(payment.Id);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Hold release failed during recovery. PaymentId={PaymentId}",
                payment.Id);
            release = WalletResult.Failed(WalletFailure.ConcurrentUpdate);
        }

        if (release.Succeeded)
        {
            var now = _time.GetUtcNow();
            if (!payment.OwnsRecoveryClaim(claimToken, now))
            {
                return LostOwnership(payment);
            }

            payment.TransitionTo(PaymentStatus.Refunded, failureReason: null, now: now);

            // Stage the integration event before the save so the payment state
            // and its outbox message are persisted in one transaction.
            await PublishEventAsync(new PaymentRefundedIntegrationEvent(
                payment.Id,
                payment.AccountId,
                GetReference(payment),
                payment.TotalAmount.Amount,
                payment.FailureReason ?? "The payment could not be completed.",
                now));

            var saved = await _store.SaveRecoveryAsync(
                payment,
                claimToken,
                CancellationToken.None);

            if (!saved)
            {
                // The refund was not persisted; the staged refund event is
                // rolled back with the failed save.
                return LostOwnership(payment);
            }

            return new PaymentRecoveryOutcome(
                payment.Id,
                PaymentRecoveryOutcomeKind.Refunded,
                payment.Status,
                payment.FailureReason);
        }

        _logger.LogWarning(
            "Hold release did not succeed during recovery; payment remains Failed for another attempt. PaymentId={PaymentId} Failure={Failure}",
            payment.Id,
            release.Failure);

        // Keep the payment Failed (not Refunded), schedule another release
        // attempt while the limit allows it, and release ownership so a later
        // worker can continue.
        var retryNow = _time.GetUtcNow();
        bool willRetry = payment.ScheduleReleaseRetry(
            retryNow,
            _recoveryOptions.ReleaseRetryDelay,
            _recoveryOptions.MaxReleaseAttempts);
        payment.ReleaseRecoveryClaim();

        var pendingSaved = await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);

        if (!pendingSaved)
        {
            return LostOwnership(payment);
        }

        if (!willRetry)
        {
            _logger.LogError(
                "Automatic hold release retries are exhausted; payment remains Failed and requires manual intervention. PaymentId={PaymentId} ReleaseAttempts={ReleaseAttempts}",
                payment.Id,
                payment.ReleaseAttempts);

            return new PaymentRecoveryOutcome(
                payment.Id,
                PaymentRecoveryOutcomeKind.ManualInterventionRequired,
                payment.Status,
                release.Failure.ToString());
        }

        return new PaymentRecoveryOutcome(
            payment.Id,
            PaymentRecoveryOutcomeKind.RefundPending,
            payment.Status,
            release.Failure.ToString());
    }

    private async Task<PaymentRecoveryOutcome> RemainUnknownAsync(
        Payment payment,
        Guid claimToken,
        string reason)
    {
        var now = _time.GetUtcNow();
        if (!payment.OwnsRecoveryClaim(claimToken, now))
        {
            return LostOwnership(payment);
        }

        payment.RecordInconclusiveRecovery(now);
        var saved = await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);

        return saved
            ? new PaymentRecoveryOutcome(
                payment.Id,
                PaymentRecoveryOutcomeKind.RemainedUnknown,
                payment.Status,
                reason)
            : LostOwnership(payment);
    }

    private async Task<PaymentRecoveryOutcome> ReleaseClaimAsync(
        Payment payment,
        Guid claimToken,
        PaymentRecoveryOutcomeKind kind)
    {
        payment.ReleaseRecoveryClaim();
        var saved = await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);

        return saved
            ? new PaymentRecoveryOutcome(payment.Id, kind, payment.Status)
            : LostOwnership(payment);
    }

    private async Task<bool> RenewClaimAsync(Payment payment, Guid claimToken)
    {
        var now = _time.GetUtcNow();
        if (!payment.OwnsRecoveryClaim(claimToken, now))
        {
            return false;
        }

        payment.RenewRecoveryClaim(claimToken, now, _recoveryOptions.LeaseDuration);
        return await _store.SaveRecoveryAsync(
            payment,
            claimToken,
            CancellationToken.None);
    }

    private PaymentRecoveryOutcome LostOwnership(Payment payment)
    {
        _logger.LogWarning(
            "Recovery worker lost ownership of the payment claim. PaymentId={PaymentId} WorkerId={WorkerId}",
            payment.Id,
            _workerId);

        return new PaymentRecoveryOutcome(
            payment.Id,
            PaymentRecoveryOutcomeKind.OwnershipLost,
            payment.Status);
    }

    private async Task PublishEventAsync<TEvent>(TEvent domainEvent)
        where TEvent : class
    {
        if (_eventPublisher is null)
        {
            return;
        }

        try
        {
            await _eventPublisher.PublishAsync(domainEvent, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Recovery event could not be staged for the outbox; the payment state is not saved. EventType={EventType}",
                typeof(TEvent).Name);
            throw;
        }
    }

    private static string GetReference(Payment payment) =>
        payment.BillerReference ?? payment.Id.ToString("N");
}