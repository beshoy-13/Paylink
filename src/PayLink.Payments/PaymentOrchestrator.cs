using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Catalog;
using PayLink.Fraud;
using PayLink.SharedKernel;

namespace PayLink.Payments;

/// <summary>
/// Runs one payment through the agreed steps, in this order:
/// idempotency claim, catalog check, fraud check, hold, biller call, outcome.
/// The class holds only ports, so it depends on no framework or database.
/// </summary>
public sealed class PaymentOrchestrator
{
    private static readonly IReadOnlyDictionary<string, string> NoFields =
        new Dictionary<string, string>();

    private readonly PaymentIdempotencyService _idempotency;
    private readonly IBillerCatalog _catalog;
    private readonly IFraudCheck _fraudCheck;
    private readonly IWalletOperations _walletOperations;
    private readonly IWalletLocator _walletLocator;
    private readonly IBillerAdapterFactory _adapterFactory;
    private readonly IPaymentStore _paymentStore;
    private readonly PaymentProcessingOptions _options;

    public PaymentOrchestrator(
        PaymentIdempotencyService idempotency,
        IBillerCatalog catalog,
        IFraudCheck fraudCheck,
        IWalletOperations walletOperations,
        IWalletLocator walletLocator,
        IBillerAdapterFactory adapterFactory,
        IPaymentStore paymentStore,
        PaymentProcessingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(idempotency);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(fraudCheck);
        ArgumentNullException.ThrowIfNull(walletOperations);
        ArgumentNullException.ThrowIfNull(walletLocator);
        ArgumentNullException.ThrowIfNull(adapterFactory);
        ArgumentNullException.ThrowIfNull(paymentStore);

        _idempotency = idempotency;
        _catalog = catalog;
        _fraudCheck = fraudCheck;
        _walletOperations = walletOperations;
        _walletLocator = walletLocator;
        _adapterFactory = adapterFactory;
        _paymentStore = paymentStore;
        _options = options ?? new PaymentProcessingOptions();
    }

    public async Task<PaymentOutcome> PayAsync(
        PaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var request = new PaymentIdempotencyRequest(
            command.AccountId,
            command.IdempotencyKey,
            command.AgentAccountId,
            command.BillerServiceId,
            command.Amount,
            command.FeeAmount,
            command.TotalAmount);

        string? reason = null;

        var result = await _idempotency.ExecuteAsync(
            request,
            async (payment, token) =>
            {
                reason = await ProcessNewPaymentAsync(payment, command, token);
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
            reason);
    }

    /// <summary>
    /// Runs the steps for a payment that owns the idempotency claim.
    /// Returns the reason when the payment does not complete.
    /// </summary>
    private async Task<string?> ProcessNewPaymentAsync(
        Payment payment,
        PaymentCommand command,
        CancellationToken cancellationToken)
    {
        var service = await _catalog.FindServiceAsync(
            payment.BillerServiceId,
            cancellationToken);

        if (service is null || !service.IsActive)
        {
            return await RejectAsync(
                payment,
                "the biller service is unknown or inactive",
                cancellationToken);
        }

        if (payment.Amount < service.MinAmount ||
            payment.Amount > service.MaxAmount)
        {
            return await RejectAsync(
                payment,
                "the amount is outside the allowed range of the service",
                cancellationToken);
        }

        var decision = await _fraudCheck.EvaluateAsync(
            new FraudCheckRequest(
                payment.AccountId,
                payment.AgentAccountId,
                payment.BillerServiceId,
                payment.TotalAmount,
                payment.CreatedAt),
            cancellationToken);

        if (!decision.Allowed)
        {
            return await RejectAsync(
                payment,
                decision.Reason ?? "the fraud check refused the payment",
                cancellationToken);
        }

        var walletId = await _walletLocator.FindWalletIdAsync(
            payment.AccountId,
            cancellationToken);

        if (walletId is null)
        {
            return await RejectAsync(
                payment,
                "the account has no wallet",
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

        switch (billerResult.Status)
        {
            case BillerPaymentStatus.Succeeded:
                return await CompleteAsync(payment, cancellationToken);

            case BillerPaymentStatus.Refused:
                return await FailAsync(
                    payment,
                    billerResult.Reason ?? "the biller refused the payment",
                    cancellationToken);

            case BillerPaymentStatus.Accepted:
            case BillerPaymentStatus.Unknown:
            default:
                // No clear answer: keep the money held and let the re-query
                // job ask again.
                payment.TransitionTo(PaymentStatus.Unknown);
                await _paymentStore.SaveAsync(payment, cancellationToken);

                return billerResult.Reason
                    ?? "the biller did not answer clearly";
        }
    }

    private async Task<BillerPaymentResult> CallBillerAsync(
        Payment payment,
        BillerService service,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        var adapter = _adapterFactory.Create(service.BillerCode);

        using var timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.BillerTimeout);

        try
        {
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
            // The biller was too slow. The result is not guessed.
            return new BillerPaymentResult(
                BillerPaymentStatus.Unknown,
                null,
                "the biller did not answer in time");
        }
    }

    private async Task<string?> CompleteAsync(
        Payment payment,
        CancellationToken cancellationToken)
    {
        // Fee income and commission are added by the Fees module later.
        // Until then the commission is zero.
        var completion = await _walletOperations.CompleteHoldAsync(
            payment.Id,
            payment.Amount,
            payment.FeeAmount,
            Money.Zero,
            payment.AgentAccountId);

        if (!completion.Succeeded)
        {
            throw new InvalidOperationException(
                $"The hold of payment '{payment.Id}' could not be completed: {completion.Failure}.");
        }

        payment.TransitionTo(PaymentStatus.Completed);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return null;
    }

    private async Task<string?> FailAsync(
        Payment payment,
        string reason,
        CancellationToken cancellationToken)
    {
        payment.TransitionTo(PaymentStatus.Failed);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        var release = await _walletOperations.ReleaseHoldAsync(payment.Id);

        if (!release.Succeeded && release.Failure != WalletFailure.HoldAlreadyReleased)
        {
            throw new InvalidOperationException(
                $"The hold of payment '{payment.Id}' could not be released: {release.Failure}.");
        }

        payment.TransitionTo(PaymentStatus.Refunded);
        await _paymentStore.SaveAsync(payment, cancellationToken);

        return reason;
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

    private static string Describe(WalletFailure failure) => failure switch
    {
        WalletFailure.InsufficientFunds => "insufficient funds",
        WalletFailure.WalletNotFound => "the wallet was not found",
        WalletFailure.InvalidAmount => "the amount is not valid",
        WalletFailure.AgentInsufficientFunds => "the agent has insufficient funds",
        WalletFailure.AgentNotFound => "the agent was not found",
        _ => $"the hold failed: {failure}"
    };

    private static PaymentOutcomeKind ToOutcomeKind(PaymentStatus status) => status switch
    {
        PaymentStatus.Completed => PaymentOutcomeKind.Completed,
        PaymentStatus.Rejected => PaymentOutcomeKind.Rejected,
        PaymentStatus.Failed or PaymentStatus.Refunded => PaymentOutcomeKind.Failed,
        PaymentStatus.Unknown => PaymentOutcomeKind.Unknown,
        _ => PaymentOutcomeKind.InProgress
    };
}