using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.SharedKernel;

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
    private readonly IWalletLocator _walletLocator;
    private readonly IFeeCalculation _feeCalculation;
    private readonly IBillerAdapterFactory _billerAdapters;
    private readonly IPaymentStore _paymentStore;
    private readonly PaymentProcessingOptions _options;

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
        PaymentProcessingOptions? options = null)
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
        _walletLocator = walletLocator;
        _feeCalculation = feeCalculation;
        _billerAdapters = billerAdapters;
        _paymentStore = paymentStore;
        _options = options ?? new PaymentProcessingOptions();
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

        var request = new PaymentIdempotencyRequest(
            command.AccountId,
            command.IdempotencyKey,
            command.AgentAccountId,
            command.BillerServiceId,
            command.Amount,
            fee,
            command.Amount + fee);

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
            processReason);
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

        var billerResult = await CallBillerAsync(
            payment,
            service,
            command.Fields ?? NoFields,
            cancellationToken);

        return billerResult.Status switch
        {
            BillerPaymentStatus.Succeeded =>
                await CompleteAsync(payment, cancellationToken),

            BillerPaymentStatus.Refused =>
                await FailAsync(
                    payment,
                    billerResult.Reason ?? "the biller refused the payment.",
                    cancellationToken),

            // Accepted means the biller took the request but has not given a
            // final answer yet, and Unknown has no clear answer. In both cases
            // the outcome is uncertain, so the hold stays.
            _ => await MarkUnknownAsync(
                payment,
                billerResult.Reason ?? "the biller did not answer clearly.",
                cancellationToken)
        };
    }

    private async Task<BillerPaymentResult> CallBillerAsync(
        Payment payment,
        BillerServiceInfo service,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        using var timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.BillerTimeout);

        try
        {
            var adapter = _billerAdapters.Create(service.BillerCode);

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
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The biller was too slow. Do not guess the result.
            return new BillerPaymentResult(
                BillerPaymentStatus.Unknown,
                null,
                "the biller did not answer in time.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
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
        // The commission part of the fee is a Fees/Commission concern and is
        // left at zero for this increment. The hold is completed here so the
        // successful payment is actually charged.
        var completion = await _walletOperations.CompleteHoldAsync(
            payment.Id,
            payment.Amount,
            payment.FeeAmount,
            Money.Zero,
            payment.AgentAccountId);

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
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return null;
    }

    private async Task<string?> RejectAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        payment.TransitionTo(PaymentStatus.Rejected);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
    }

    private async Task<string?> FailAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        // Releasing the hold for a confirmed failure belongs to the refund
        // flow (Failed -> Refunded). This layer only records the failure and
        // keeps the hold for that flow.
        payment.TransitionTo(PaymentStatus.Failed);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
    }

    private async Task<string?> MarkUnknownAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        // The outcome is uncertain, so the hold must stay until re-query or
        // reconciliation resolves it.
        payment.TransitionTo(PaymentStatus.Unknown);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
    }

    private async Task<ServiceCheck> CheckServiceAsync(
        Guid billerServiceId,
        Money amount,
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

        return ServiceCheck.Allowed(service);
    }

    private static PaymentOutcome Invalid(string reason) =>
        new(PaymentOutcomeKind.InvalidRequest, null, null, reason);

    private static bool TryValidate(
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