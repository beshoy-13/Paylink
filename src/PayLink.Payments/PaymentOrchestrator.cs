using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Payments;

/// <summary>
/// Runs one payment through the agreed steps, in order:
/// request validation and fee calculation, idempotency lookup, biller/service
/// re-check, idempotency claim, fraud check, wallet hold, state transitions,
/// biller call, and outcome.
/// The class holds only ports, so it depends on no framework or database.
/// </summary>
public sealed class PaymentOrchestrator
{
    private static readonly IReadOnlyDictionary<string, string> NoFields =
        new Dictionary<string, string>();

    private readonly PaymentIdempotencyService _idempotency;
    private readonly IPaymentIdempotencyStore _idempotencyStore;
    private readonly IBillerCatalog _catalog;
    private readonly IFraudAssessment _fraudAssessment;
    private readonly IWalletOperations _walletOperations;
    private readonly PaymentSettlementService _settlement;
    private readonly IWalletLocator _walletLocator;
    private readonly IFeeCalculation _feeCalculation;
    private readonly IBillerAdapterFactory _billerAdapters;
    private readonly IPaymentStore _paymentStore;
    private readonly PaymentProcessingOptions _options;
    private readonly PaymentLimitOptions _limitOptions;
    private readonly ILogger<PaymentOrchestrator> _logger;
    private readonly IEventPublisher? _eventPublisher;

    public PaymentOrchestrator(
        PaymentIdempotencyService idempotency,
        IPaymentIdempotencyStore idempotencyStore,
        IBillerCatalog catalog,
        IFraudAssessment fraudAssessment,
        IWalletOperations walletOperations,
        IWalletLocator walletLocator,
        IFeeCalculation feeCalculation,
        IBillerAdapterFactory billerAdapters,
        IPaymentStore paymentStore,
        PaymentProcessingOptions? options = null,
        ILogger<PaymentOrchestrator>? logger = null,
        IEventPublisher? eventPublisher = null,
        PaymentLimitOptions? limitOptions = null)
    {
        ArgumentNullException.ThrowIfNull(idempotency);
        ArgumentNullException.ThrowIfNull(idempotencyStore);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(fraudAssessment);
        ArgumentNullException.ThrowIfNull(walletOperations);
        ArgumentNullException.ThrowIfNull(walletLocator);
        ArgumentNullException.ThrowIfNull(feeCalculation);
        ArgumentNullException.ThrowIfNull(billerAdapters);
        ArgumentNullException.ThrowIfNull(paymentStore);

        _idempotency = idempotency;
        _idempotencyStore = idempotencyStore;
        _catalog = catalog;
        _fraudAssessment = fraudAssessment;
        _walletOperations = walletOperations;
        _settlement = new PaymentSettlementService(feeCalculation, walletOperations);
        _walletLocator = walletLocator;
        _feeCalculation = feeCalculation;
        _billerAdapters = billerAdapters;
        _paymentStore = paymentStore;
        _options = options ?? new PaymentProcessingOptions();
        _limitOptions = limitOptions ?? new PaymentLimitOptions();
        _logger = logger ?? NullLogger<PaymentOrchestrator>.Instance;
        _eventPublisher = eventPublisher;
    }

    /// <summary>
    /// Processes one pay request. A duplicate key replays the original payment,
    /// and a key reused with different data is refused by the idempotency
    /// contract. The method never retries a biller call on its own.
    /// </summary>
    public async Task<PaymentOutcome> PayAsync(
        PaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (TryValidate(command, out var validationReason))
        {
            return Invalid(validationReason ?? "the request is not valid.");
        }

        Money fee;
        try
        {
            fee = _feeCalculation.CalculateFee(command.BillerServiceId, command.Amount);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Invalid("the bill amount is not valid.");
        }
        catch (FeeRuleNotFoundException)
        {
            return Invalid("no fee rule is configured for the biller service.");
        }

        var total = command.Amount + fee;
        var request = new PaymentIdempotencyRequest(
            command.AccountId,
            command.IdempotencyKey,
            command.AgentAccountId,
            command.BillerServiceId,
            command.Amount,
            fee,
            total,
            command.Fields);

        // The design checks the catalog before the payment exists. The
        // idempotency contract creates the payment when it claims the key, so
        // this read decides whether a new key may claim at all. Duplicates are
        // left to the service, which replays the original result.
        var existing = await _idempotencyStore.FindAsync(
            command.AccountId,
            command.IdempotencyKey,
            cancellationToken);

        BillerServiceInfo? service = null;
        if (existing is null)
        {
            var check = await CheckServiceAsync(
                command.BillerServiceId,
                command.Amount,
                command.Fields,
                cancellationToken);

            if (check.Service is null)
            {
                return Invalid(check.Reason ?? "the biller service is not available.");
            }

            service = check.Service;
        }

        string? processReason = null;

        var result = await _idempotency.ExecuteAsync(
            request,
            async (payment, token) =>
            {
                var resolvedService = service;
                if (resolvedService is null)
                {
                    // Only reachable when an entry appeared between the lookup
                    // above and the claim, so the claim itself did not win.
                    var check = await CheckServiceAsync(
                        payment.BillerServiceId,
                        payment.Amount,
                        command.Fields,
                        token);

                    if (check.Service is null)
                    {
                        processReason = await RejectAsync(
                            payment,
                            check.Reason ?? "the biller service is not available.",
                            token);
                        return;
                    }

                    resolvedService = check.Service;
                }

                processReason = await ProcessNewPaymentAsync(
                    payment,
                    command,
                    resolvedService,
                    token);
            },
            cancellationToken);

        if (result.Status == PaymentIdempotencyStatus.InProgress)
        {
            return new PaymentOutcome(
                PaymentOutcomeKind.InProgress,
                result.Payment.Id,
                result.Payment.Status,
                "The payment is still being processed.");
        }

        return new PaymentOutcome(
            ToOutcomeKind(result.Payment.Status),
            result.Payment.Id,
            result.Payment.Status,
            processReason ?? result.Payment.FailureReason);
    }

    /// <summary>
    /// Runs the steps for the request that owns the idempotency claim.
    /// Returns the reason when the payment does not complete.
    /// </summary>
    private async Task<string?> ProcessNewPaymentAsync(
        Payment payment,
        PaymentCommand command,
        BillerServiceInfo service,
        CancellationToken cancellationToken)
    {
        var decision = await _fraudAssessment.EvaluateAsync(
            new FraudAssessmentRequest(
                payment.AccountId,
                payment.AgentAccountId,
                payment.BillerServiceId,
                payment.Amount,
                payment.CreatedAt),
            cancellationToken);

        if (!decision.Allowed)
        {
            return await RejectAsync(
                payment,
                decision.Reason ?? "the fraud check refused the payment.",
                cancellationToken);
        }

        var walletId = await _walletLocator.FindWalletIdAsync(
            payment.AccountId,
            cancellationToken);

        if (walletId is null)
        {
            return await RejectAsync(
                payment,
                "the account has no wallet.",
                cancellationToken);
        }

        var hold = await _walletOperations.PlaceHoldAsync(
            walletId.Value,
            payment.Id,
            payment.TotalAmount);

        if (!hold.Succeeded)
        {
            return await RejectAsync(
                payment,
                Describe(hold.Failure),
                cancellationToken);
        }

        payment.TransitionTo(PaymentStatus.FundsHeld);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        payment.TransitionTo(PaymentStatus.SentToBiller);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        // Resolve the adapter before calling the biller. A missing/unsupported
        // adapter is a known failure and must not be treated as an uncertain
        // biller outcome.
        IBillerAdapter adapter;
        try
        {
            adapter = _billerAdapters.Create(service.BillerCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Biller adapter lookup failed. PaymentId={PaymentId} BillerCode={BillerCode}",
                payment.Id,
                service.BillerCode);

            return await FailAsync(
                payment,
                $"no biller adapter is configured for '{service.BillerCode}'.",
                cancellationToken);
        }

        var billerResult = await CallBillerAsync(
            payment,
            adapter,
            service,
            command.Fields ?? NoFields,
            cancellationToken);

        // After the biller call returns, persist the outcome even if the client
        // disconnected. This avoids leaving a processed payment stuck as
        // SentToBiller with an InProgress idempotency record.
        return billerResult.Status switch
        {
            BillerPaymentStatus.Succeeded =>
                await CompleteAsync(payment, CancellationToken.None),

            BillerPaymentStatus.Refused =>
                await FailAsync(
                    payment,
                    billerResult.Reason ?? "the biller refused the payment.",
                    CancellationToken.None),

            // Accepted means the biller took the request but has not given a
            // final answer yet, and Unknown has no clear answer. In both cases
            // the outcome is uncertain, so the hold stays.
            _ => await MarkUnknownAsync(
                payment,
                billerResult.Reason ?? "the biller did not answer clearly.",
                CancellationToken.None)
        };
    }

    private async Task<BillerPaymentResult> CallBillerAsync(
        Payment payment,
        IBillerAdapter adapter,
        BillerServiceInfo service,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        // Once the biller call starts, client disconnect must not cancel it.
        // Keep the configured biller timeout as the only cancellation source.
        using var timeout = new CancellationTokenSource(_options.BillerTimeout);

        try
        {
            // One attempt only. A timeout or an unclear answer is recorded as
            // Unknown; the re-query/reconciliation flow resolves it later.
            return await adapter.PayAsync(
                new BillerPaymentRequest(
                    payment.Id.ToString("N"),
                    service.ServiceCode,
                    payment.Amount,
                    fields),
                timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            // The biller was too slow. Do not guess the result.
            return new BillerPaymentResult(
                BillerPaymentStatus.Unknown,
                null,
                "the biller did not answer in time.");
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Biller call failed after the request may have been sent. PaymentId={PaymentId} BillerCode={BillerCode}",
                payment.Id,
                service.BillerCode);

            // The call failed after the request may have reached the biller.
            // The safe result is Unknown, not a confirmed failure.
            return new BillerPaymentResult(
                BillerPaymentStatus.Unknown,
                null,
                "the biller call failed before a clear result was received.");
        }
    }

    private async Task<string?> CompleteAsync(
        Payment payment,
        CancellationToken cancellationToken)
    {
        // Settlement inputs (including commission) are shared with recovery so
        // both payment flows always charge the hold the same way.
        var completion = await _settlement.CompleteHoldAsync(payment);

        if (!completion.Succeeded)
        {
            // The biller confirmed but the charge could not be posted. The
            // outcome is not a confirmed payment, so keep the hold and let
            // reconciliation resolve it.
            return await MarkUnknownAsync(
                payment,
                $"the biller confirmed the payment but the charge could not be completed: {completion.Failure}.",
                cancellationToken);
        }

        payment.TransitionTo(PaymentStatus.Completed);

        // Stage the integration event in the same DbContext transaction as the
        // payment state change, then persist both in one SaveChanges call. This
        // keeps the payment state and its outbox message atomic: either both
        // are stored or neither is.
        await PublishEventAsync(new PaymentCompletedIntegrationEvent(
            payment.Id,
            payment.AccountId,
            GetReference(payment),
            payment.Amount.Amount,
            payment.FeeAmount.Amount,
            payment.TotalAmount.Amount,
            DateTimeOffset.UtcNow));

        if (!await _paymentStore.SaveAsync(payment, cancellationToken))
        {
            _logger.LogWarning(
                "Payment completion was not persisted; the staged completion event is rolled back. PaymentId={PaymentId}",
                payment.Id);
            return "the payment completion could not be persisted.";
        }

        return null;
    }

    private async Task<string?> RejectAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        payment.TransitionTo(PaymentStatus.Rejected, reason);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
    }

    private async Task<string?> FailAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        // Confirmed failure: record Failed first, then release the hold and move
        // to Refunded. ReleaseHoldAsync is a Payments->Accounts port; Accounts owns
        // the ledger implementation. The port is idempotent by contract.
        payment.TransitionTo(PaymentStatus.Failed, reason);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        // Release the hold. A release failure is an Accounts-owned follow-up
        // and must not mask the already-confirmed payment failure, so it is
        // caught here. Event staging is different: if it fails, the refund is
        // not persisted and the exception propagates.
        WalletResult? release = null;
        try
        {
            release = await _walletOperations.ReleaseHoldAsync(payment.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Hold release after confirmed failure threw. PaymentId={PaymentId}",
                payment.Id);
        }

        if (release is not null && release.Succeeded)
        {
            payment.TransitionTo(PaymentStatus.Refunded);

            // Stage the integration event before the save so the payment state
            // and its outbox message are persisted in one transaction. A failure
            // here propagates; the refund is not reported as persisted.
            await PublishEventAsync(new PaymentRefundedIntegrationEvent(
                payment.Id,
                payment.AccountId,
                GetReference(payment),
                payment.TotalAmount.Amount,
                payment.FailureReason ?? "The payment could not be completed.",
                DateTimeOffset.UtcNow));

            if (!await _paymentStore.SaveAsync(payment, cancellationToken))
            {
                _logger.LogWarning(
                    "Payment refund was not persisted; the staged refund event is rolled back. PaymentId={PaymentId}",
                    payment.Id);
            }
        WalletResult release;
        try
        {
            release = await _walletOperations.ReleaseHoldAsync(payment.Id);
        }
        else if (release is not null)
        {
            _logger.LogWarning(
                "Hold release after confirmed failure did not succeed. PaymentId={PaymentId} Failure={Failure}",
                payment.Id,
                release.Failure);
        }
        catch (Exception ex)
        {
            // Do not mask the confirmed payment failure. Refund/release is an
            // Accounts-owned follow-up; leave payment as Failed so reconciliation
            // or a refund workflow can complete it.
            _logger.LogError(
                ex,
                "Hold release after confirmed failure threw. PaymentId={PaymentId}",
                payment.Id);
            await PublishFailedEventAsync(payment);
            return reason;
        }

        if (!release.Succeeded)
        {
            _logger.LogWarning(
                "Hold release after confirmed failure did not succeed. PaymentId={PaymentId} Failure={Failure}",
                payment.Id,
                release.Failure);
            await PublishFailedEventAsync(payment);
            return reason;
        }

        payment.TransitionTo(PaymentStatus.Refunded);
        await PublishEventAsync(new PaymentRefundedIntegrationEvent(
            payment.Id,
            payment.AccountId,
            GetReference(payment),
            payment.TotalAmount.Amount,
            payment.FailureReason ?? "The payment could not be completed.",
            DateTimeOffset.UtcNow));
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
    }

    private Task PublishFailedEventAsync(Payment payment) =>
        PublishEventAsync(new PaymentFailedIntegrationEvent(
            payment.Id,
            payment.AccountId,
            GetReference(payment),
            payment.TotalAmount.Amount,
            payment.FailureReason ?? "The payment could not be completed.",
            DateTimeOffset.UtcNow));

    private async Task<string?> MarkUnknownAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        // The outcome is uncertain, so the hold must stay until re-query or
        // reconciliation resolves it.
        // Do not store a failure reason for uncertain outcomes.
        payment.TransitionTo(PaymentStatus.Unknown);

        // Stage the integration event before the save so the payment state and
        // its outbox message are persisted in one transaction.
        await PublishEventAsync(new PaymentProcessingIntegrationEvent(
            payment.Id,
            payment.AccountId,
            GetReference(payment),
            payment.Amount.Amount,
            DateTimeOffset.UtcNow));

        if (!await _paymentStore.SaveAsync(payment, cancellationToken))
        {
            _logger.LogWarning(
                "Unknown payment outcome was not persisted; the staged processing event is rolled back. PaymentId={PaymentId}",
                payment.Id);
            return "the payment outcome could not be persisted.";
        }

        return reason;
    }

    private async Task PublishEventAsync<TEvent>(TEvent domainEvent)
        where TEvent : class
    {
        if (_eventPublisher is null)
        {
            _logger.LogWarning(
                "Payment event was not published because no event publisher is configured. EventType={EventType}",
                typeof(TEvent).Name);
            return;
        }

        try
        {
            await _eventPublisher.PublishAsync(domainEvent, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Payment event could not be staged for the outbox; the payment state will not be saved. EventType={EventType}",
                typeof(TEvent).Name);
            throw;
        }
    }

    private static string GetReference(Payment payment) =>
        payment.BillerReference ?? payment.Id.ToString("N");

    private async Task<ServiceCheck> CheckServiceAsync(
        Guid billerServiceId,
        Money amount,
        IReadOnlyDictionary<string, string>? fields,
        CancellationToken cancellationToken)
    {
        var service = await _catalog.FindServiceAsync(
            billerServiceId,
            cancellationToken);

        if (service is null || !service.IsActive)
        {
            return ServiceCheck.Refused(
                "the biller service is unknown or inactive.");
        }

        if (amount < service.MinAmount)
        {
            return ServiceCheck.Refused(
                $"the amount is below the {service.MinAmount.Amount:0.00} EGP minimum of the service.");
        }

        if (amount > service.MaxAmount)
        {
            return ServiceCheck.Refused(
                $"the amount is above the {service.MaxAmount.Amount:0.00} EGP maximum of the service.");
        }

        if (service.RequiredFields is { Count: > 0 } requiredFields)
        {
            foreach (BillerRequiredField field in requiredFields)
            {
                if (fields is null ||
                    !fields.TryGetValue(field.Name, out string? value) ||
                    string.IsNullOrWhiteSpace(value))
                {
                    return ServiceCheck.Refused(
                        $"the required field '{field.Name}' is missing.");
                }
            }
        }

        return ServiceCheck.Allowed(service);
    }

    private static PaymentOutcome Invalid(string reason) =>
        new(PaymentOutcomeKind.InvalidRequest, null, null, reason);

    private bool TryValidate(
        PaymentCommand command,
        out string? reason)
    {
        reason = command.AccountId == Guid.Empty
            ? "an account id is required."
            : command.BillerServiceId == Guid.Empty
                ? "a biller service id is required."
                : string.IsNullOrWhiteSpace(command.IdempotencyKey)
                    ? "an idempotency key is required."
                    : command.IdempotencyKey.Length > 255
                        ? "an idempotency key cannot exceed 255 characters."
                        : command.Amount <= Money.Zero
                            ? "the bill amount must be greater than zero."
                            : command.Amount < Money.Of(_limitOptions.MinimumSinglePayment)
                                ? $"the amount is below the {_limitOptions.MinimumSinglePayment:0.00} EGP minimum."
                            : command.Amount > Money.Of(_limitOptions.MaximumSinglePayment)
                                ? $"the amount is above the {_limitOptions.MaximumSinglePayment:0.00} EGP maximum."
                            : null;

        return reason is not null;
    }

    private static string Describe(WalletFailure failure) => failure switch
    {
        WalletFailure.InsufficientFunds => "insufficient funds.",
        WalletFailure.WalletNotFound => "the wallet was not found.",
        WalletFailure.InvalidAmount => "the amount is not valid.",
        WalletFailure.AgentInsufficientFunds => "the agent has insufficient funds.",
        WalletFailure.AgentNotFound => "the agent was not found.",
        _ => $"the hold failed: {failure}."
    };

    private static PaymentOutcomeKind ToOutcomeKind(PaymentStatus status) =>
        status switch
        {
            PaymentStatus.Completed => PaymentOutcomeKind.Completed,
            PaymentStatus.Rejected => PaymentOutcomeKind.Rejected,
            PaymentStatus.Failed or PaymentStatus.Refunded => PaymentOutcomeKind.Failed,
            PaymentStatus.Unknown => PaymentOutcomeKind.Unknown,
            _ => PaymentOutcomeKind.InProgress
        };

    private sealed record ServiceCheck(BillerServiceInfo? Service, string? Reason)
    {
        public static ServiceCheck Allowed(BillerServiceInfo service) =>
            new(service, null);

        public static ServiceCheck Refused(string reason) =>
            new(null, reason);
    }
}