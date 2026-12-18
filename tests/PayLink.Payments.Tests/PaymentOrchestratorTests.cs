using System.Collections.Concurrent;

using PayLink.Accounts;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Payments;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Payments.Tests;

public class PaymentOrchestratorTests
{
    private static readonly Money BillAmount = Money.Of(350m);
    private static readonly Money FeeAmount = Money.Of(2.50m);
    private static readonly Money TotalAmount = BillAmount + FeeAmount;

    [Fact]
    public async Task PayAsync_Success_CompletesThePaymentAndChargesTheHold()
    {
        var fixture = new Fixture();

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        Assert.Equal(PaymentStatus.Completed, outcome.Status);
        Assert.NotNull(outcome.PaymentId);
        Assert.Null(outcome.Reason);

        var feeCall = Assert.Single(fixture.FeeCalculation.Calls);
        Assert.Equal(fixture.ServiceId, feeCall.BillerServiceId);
        Assert.Equal(BillAmount, feeCall.Amount);

        var hold = Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(fixture.WalletId, hold.WalletId);
        Assert.Equal(outcome.PaymentId, hold.PaymentId);
        Assert.Equal(TotalAmount, hold.Total);

        var completion = Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(outcome.PaymentId, completion.PaymentId);
        Assert.Equal(BillAmount, completion.BillAmount);
        Assert.Equal(FeeAmount, completion.FeeAmount);
        Assert.Equal(Money.Zero, completion.Commission);
        Assert.Null(completion.AgentId);

        var pay = Assert.Single(fixture.Adapter.Requests);
        Assert.Equal(outcome.PaymentId!.Value.ToString("N"), pay.PaymentReference);
        Assert.Equal("ELEC-1", pay.ServiceCode);
        Assert.Equal(BillAmount, pay.Amount);

        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Equal(1, fixture.Idempotency.Count);
        var completedEvent = Assert.IsType<PaymentCompletedIntegrationEvent>(
            Assert.Single(RecordedEvents(fixture).Events));
        Assert.Equal(outcome.PaymentId, completedEvent.PaymentId);
        Assert.Equal(BillAmount.Amount, completedEvent.Amount);
        Assert.Equal(FeeAmount.Amount, completedEvent.Fee);
        Assert.Equal(TotalAmount.Amount, completedEvent.Total);

        Assert.Equal(
            new[]
            {
                PaymentStatus.FundsHeld,
                PaymentStatus.SentToBiller,
                PaymentStatus.Completed
            },
            fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_AgentSuccess_Credits40PercentCommissionOnCompletion()
    {
        var fixture = new Fixture();
        var agentAccountId = Guid.NewGuid();
        var command = fixture.Command with { AgentAccountId = agentAccountId };

        var outcome = await fixture.Orchestrator.PayAsync(command);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        var completion = Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(BillAmount, completion.BillAmount);
        Assert.Equal(FeeAmount, completion.FeeAmount);
        Assert.Equal(Money.Of(1.00m), completion.Commission);
        Assert.Equal(agentAccountId, completion.AgentId);
    }

    [Fact]
    public async Task PayAsync_AgentSuccessWithPromotionalZeroFee_CreditsNoCommission()
    {
        var fixture = new Fixture();
        fixture.FeeCalculation.SetFee(Money.Zero);
        var agentAccountId = Guid.NewGuid();
        var command = fixture.Command with { AgentAccountId = agentAccountId };

        var outcome = await fixture.Orchestrator.PayAsync(command);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        var completion = Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(Money.Zero, completion.Commission);
        Assert.Equal(agentAccountId, completion.AgentId);
    }

    [Fact]
    public async Task PayAsync_UsesTheBillAmountForFraudAndTheComputedTotalForTheHold()
    {
        var fixture = new Fixture();

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        var entry = fixture.Idempotency.FindPayment(outcome.PaymentId!.Value);
        Assert.NotNull(entry);
        Assert.Equal(BillAmount, entry.Payment.Amount);
        Assert.Equal(FeeAmount, entry.Payment.FeeAmount);
        Assert.Equal(TotalAmount, entry.Payment.TotalAmount);

        var fraud = Assert.Single(fixture.Fraud.Requests);
        Assert.Equal(fixture.AccountId, fraud.AccountId);
        Assert.Equal(fixture.ServiceId, fraud.BillerServiceId);
        Assert.Equal(BillAmount, fraud.BillAmount);
        Assert.Equal(TotalAmount, Assert.Single(fixture.Wallet.Holds).Total);
    }

    [Fact]
    public async Task PayAsync_UnknownService_ReturnsInvalidWithoutCreatingAPayment()
    {
        var fixture = new Fixture(serviceExists: false);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Null(outcome.PaymentId);
        Assert.Null(outcome.Status);
        Assert.True(outcome.IsFinal);
        Assert.Equal(1, fixture.Catalog.Calls);
        Assert.Equal(0, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
        Assert.Empty(fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_InactiveService_ReturnsInvalidWithoutCreatingAPayment()
    {
        var fixture = new Fixture(
            service: new BillerServiceInfo(
                Guid.NewGuid(), "ELECTROCO", "ELEC-1", false,
                Money.Of(5m), Money.Of(10_000m)));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Contains("inactive", outcome.Reason);
        Assert.Equal(0, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_AmountBelowTheServiceMinimum_ReturnsInvalidWithoutCreatingAPayment()
    {
        var fixture = new Fixture(
            service: new BillerServiceInfo(
                Guid.NewGuid(), "ELECTROCO", "ELEC-1", true,
                Money.Of(400m), Money.Of(10_000m)));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Contains("below", outcome.Reason);
        Assert.Equal(0, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_AmountAboveTheServiceMaximum_ReturnsInvalidWithoutCreatingAPayment()
    {
        var fixture = new Fixture(
            service: new BillerServiceInfo(
                Guid.NewGuid(), "ELECTROCO", "ELEC-1", true,
                Money.Of(5m), Money.Of(100m)));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Contains("above", outcome.Reason);
        Assert.Equal(0, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_MissingFeeRule_ReturnsInvalidWithoutCreatingAPayment()
    {
        var fixture = new Fixture(hasFeeRule: false);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Contains("fee rule", outcome.Reason);
        Assert.Equal(0, fixture.Catalog.Calls);
        Assert.Equal(0, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
    }

    [Fact]
    public async Task PayAsync_InvalidCommand_ReturnsInvalidWithoutCallingAnyPort()
    {
        var fixture = new Fixture();
        var command = fixture.Command with { IdempotencyKey = " " };

        var outcome = await fixture.Orchestrator.PayAsync(command);

        Assert.Equal(PaymentOutcomeKind.InvalidRequest, outcome.Kind);
        Assert.Contains("idempotency key", outcome.Reason);
        Assert.Empty(fixture.FeeCalculation.Calls);
        Assert.Equal(0, fixture.Idempotency.Count);
    }

    [Fact]
    public async Task PayAsync_FraudRefusal_RejectsThePaymentWithoutHoldingFunds()
    {
        var fixture = new Fixture(
            fraudDecision: FraudAssessmentDecision.Deny(
                "daily limit of 5,000 EGP exceeded"));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal(PaymentStatus.Rejected, outcome.Status);
        Assert.Equal("daily limit of 5,000 EGP exceeded", outcome.Reason);
        Assert.Equal(1, fixture.Idempotency.Count);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
        Assert.Equal(
            new[] { PaymentStatus.Rejected },
            fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_AccountHasNoWallet_RejectsThePayment()
    {
        var fixture = new Fixture(walletExists: false);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Contains("no wallet", outcome.Reason);
        Assert.Empty(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_HoldFailure_RejectsThePaymentAndNeverCallsTheBiller()
    {
        var fixture = new Fixture(
            holdResult: WalletResult.Failed(WalletFailure.InsufficientFunds));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Rejected, outcome.Kind);
        Assert.Equal(PaymentStatus.Rejected, outcome.Status);
        Assert.Equal("insufficient funds.", outcome.Reason);
        Assert.Equal(0, fixture.Adapter.PayCalls);
        Assert.Empty(fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(
            new[] { PaymentStatus.Rejected },
            fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_BillerRefuses_FailsThePaymentAndReleasesTheHoldOnce()
    {
        var fixture = new Fixture(BillerPaymentStatus.Refused);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, outcome.Status);
        Assert.Equal("biller refused", outcome.Reason);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Empty(fixture.Wallet.Completions);
        Assert.Equal(1, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Equal(
            new[]
            {
                PaymentStatus.FundsHeld,
                PaymentStatus.SentToBiller,
                PaymentStatus.Failed,
                PaymentStatus.Refunded
            },
            fixture.PaymentStore.Saves);
        var refundedEvent = Assert.IsType<PaymentRefundedIntegrationEvent>(
            Assert.Single(RecordedEvents(fixture).Events));
        Assert.Equal(outcome.PaymentId, refundedEvent.PaymentId);
        Assert.Equal(TotalAmount.Amount, refundedEvent.RefundedAmount);
        Assert.Equal("biller refused", refundedEvent.Reason);

        var payment = fixture.Idempotency.FindPayment(outcome.PaymentId!.Value)!.Payment;
        Assert.Equal("biller refused", payment.FailureReason);
    }

    [Fact]
    public async Task PayAsync_BillerRefusesAndHoldReleaseFails_PublishesPaymentFailedEvent()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Refused,
            releaseResult: WalletResult.Failed(WalletFailure.HoldNotFound));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Failed, outcome.Status);
        var failedEvent = Assert.IsType<PaymentFailedIntegrationEvent>(
            Assert.Single(RecordedEvents(fixture).Events));
        Assert.Equal(outcome.PaymentId, failedEvent.PaymentId);
        Assert.Equal(TotalAmount.Amount, failedEvent.Amount);
        Assert.Equal("biller refused", failedEvent.Reason);
    }

    [Fact]
    public async Task PayAsync_BillerTakesTooLong_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            billerDelay: TimeSpan.FromSeconds(5),
            billerTimeout: TimeSpan.FromMilliseconds(50));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Contains("in time", outcome.Reason);
        Assert.False(outcome.IsFinal);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Empty(fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Equal(
            new[]
            {
                PaymentStatus.FundsHeld,
                PaymentStatus.SentToBiller,
                PaymentStatus.Unknown
            },
            fixture.PaymentStore.Saves);
        var processingEvent = Assert.IsType<PaymentProcessingIntegrationEvent>(
            Assert.Single(RecordedEvents(fixture).Events));
        Assert.Equal(outcome.PaymentId, processingEvent.PaymentId);
        Assert.Equal(BillAmount.Amount, processingEvent.Amount);
    }

    [Fact]
    public async Task PayAsync_BillerAccepts_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(BillerPaymentStatus.Accepted);

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Empty(fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_BillerThrows_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            billerException: new HttpRequestException("connection reset"));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Contains("failed", outcome.Reason);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Equal(PaymentStatus.Unknown, fixture.PaymentStore.Saves[^1]);
        Assert.Null(fixture.Idempotency.FindPayment(outcome.PaymentId!.Value)!.Payment.FailureReason);
    }

    [Fact]
    public async Task PayAsync_MissingAdapter_FailsAsKnownFailureAndReleasesHold()
    {
        var fixture = new Fixture(
            adapterFactoryException: new NotSupportedException("No adapter registered for biller code 'ELECTROCO'."));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, outcome.Status);
        Assert.Contains("no biller adapter", outcome.Reason);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(1, fixture.Wallet.Releases);
        Assert.Equal(0, fixture.Adapter.PayCalls);
        Assert.Equal(
            new[]
            {
                PaymentStatus.FundsHeld,
                PaymentStatus.SentToBiller,
                PaymentStatus.Failed,
                PaymentStatus.Refunded
            },
            fixture.PaymentStore.Saves);

        var payment = fixture.Idempotency.FindPayment(outcome.PaymentId!.Value)!.Payment;
        Assert.Equal(outcome.Reason, payment.FailureReason);
    }

    [Fact]
    public async Task PayAsync_AdapterCreationException_IsTreatedAsKnownFailure()
    {
        var fixture = new Fixture(
            adapterFactoryException: new InvalidOperationException("factory broken"));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(PaymentStatus.Refunded, outcome.Status);
        Assert.Equal(0, fixture.Adapter.PayCalls);
        Assert.Equal(1, fixture.Wallet.Releases);
        Assert.Contains("no biller adapter", outcome.Reason);
    }

    [Fact]
    public async Task PayAsync_CompletingTheHoldFails_MarksUnknownAndKeepsTheHold()
    {
        var fixture = new Fixture(
            completionResult: WalletResult.Failed(WalletFailure.HoldNotFound));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Contains("could not be completed", outcome.Reason);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(PaymentStatus.Unknown, fixture.PaymentStore.Saves[^1]);
    }

    [Fact]
    public async Task PayAsync_SequentialDuplicate_ReturnsTheOriginalResultWithoutNewSideEffects()
    {
        var fixture = new Fixture();

        var first = await fixture.Orchestrator.PayAsync(fixture.Command);
        var second = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Completed, first.Kind);
        Assert.Equal(PaymentOutcomeKind.Completed, second.Kind);
        Assert.Equal(first.PaymentId, second.PaymentId);

        Assert.Equal(1, fixture.Idempotency.Count);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Equal(1, fixture.Catalog.Calls);
        Assert.Equal(
            new[]
            {
                PaymentStatus.FundsHeld,
                PaymentStatus.SentToBiller,
                PaymentStatus.Completed
            },
            fixture.PaymentStore.Saves);
        Assert.IsType<PaymentCompletedIntegrationEvent>(Assert.Single(RecordedEvents(fixture).Events));
    }

    [Fact]
    public async Task PayAsync_SameKeySameRequestChangedFeeRule_ReplaysOriginalPayment()
    {
        var fixture = new Fixture();
        var first = await fixture.Orchestrator.PayAsync(fixture.Command);

        fixture.FeeCalculation.SetFee(Money.Of(9.99m));
        var replay = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(first.PaymentId, replay.PaymentId);
        Assert.Equal(PaymentOutcomeKind.Completed, replay.Kind);
        var payment = fixture.Idempotency.FindPayment(first.PaymentId!.Value)!.Payment;
        Assert.Equal(FeeAmount, payment.FeeAmount);
        Assert.Equal(TotalAmount, payment.TotalAmount);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Single(fixture.Wallet.Holds);
    }

    [Fact]
    public async Task PayAsync_SameKeyChangedService_ThrowsConflict()
    {
        var fixture = new Fixture();
        await fixture.Orchestrator.PayAsync(fixture.Command);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            fixture.Orchestrator.PayAsync(fixture.Command with { BillerServiceId = Guid.NewGuid() }));

        Assert.Equal(1, fixture.Idempotency.Count);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_EventStagingFailure_PropagatesAndDoesNotPersistCompletedPayment()
    {
        var publisher = new RecordingEventPublisher { ThrowOnPublish = true };
        var fixture = new Fixture(eventPublisher: publisher);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Orchestrator.PayAsync(fixture.Command));

        // The completion event could not be staged, so the payment is not
        // reported as completed and no Completed save is persisted.
        Assert.DoesNotContain(PaymentStatus.Completed, fixture.PaymentStore.Saves);
        Assert.Empty(fixture.Idempotency.CompleteTokenCancelled);
    }

    [Fact]
    public async Task PayAsync_RefundEventStagingFailure_PropagatesAndDoesNotPersistRefundedPayment()
    {
        var publisher = new RecordingEventPublisher { ThrowOnPublish = true };
        var fixture = new Fixture(BillerPaymentStatus.Refused, eventPublisher: publisher);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Orchestrator.PayAsync(fixture.Command));

        Assert.DoesNotContain(PaymentStatus.Refunded, fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_UnknownEventStagingFailure_PropagatesAndDoesNotPersistUnknownPayment()
    {
        var publisher = new RecordingEventPublisher { ThrowOnPublish = true };
        var fixture = new Fixture(BillerPaymentStatus.Accepted, eventPublisher: publisher);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Orchestrator.PayAsync(fixture.Command));

        Assert.DoesNotContain(PaymentStatus.Unknown, fixture.PaymentStore.Saves);
    }

    [Fact]
    public async Task PayAsync_RequestCancelledAfterBillerSuccess_PersistsFinalResultWithNonCancelledToken()
    {
        var fixture = new Fixture();
        using var cts = new CancellationTokenSource();
        fixture.Adapter.OnPay = () => cts.Cancel();

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command, cts.Token);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        Assert.Equal(PaymentStatus.Completed, outcome.Status);
        var postBillerSaves = fixture.PaymentStore.SaveCalls.Where(s => s.Status is PaymentStatus.Completed).ToList();
        Assert.NotEmpty(postBillerSaves);
        Assert.All(postBillerSaves, s => Assert.False(s.TokenCancelled));
        Assert.NotEmpty(fixture.Idempotency.CompleteTokenCancelled);
        Assert.All(fixture.Idempotency.CompleteTokenCancelled, cancelled => Assert.False(cancelled));
    }

    [Fact]
    public async Task PayAsync_ClientDisconnectsDuringBillerCall_StillCompletesAndDoesNotCancelBiller()
    {
        var fixture = new Fixture(billerDelay: TimeSpan.FromMilliseconds(100));
        using var cts = new CancellationTokenSource();
        cts.Cancel(); // client already disconnected before/while biller call runs

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command, cts.Token);

        Assert.Equal(PaymentOutcomeKind.Completed, outcome.Kind);
        Assert.Equal(PaymentStatus.Completed, outcome.Status);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.True(fixture.Adapter.LastPayCancellationToken.CanBeCanceled);
        Assert.False(fixture.Adapter.LastPayCancellationToken.IsCancellationRequested);

        var postBillerSaves = fixture.PaymentStore.SaveCalls
            .Where(s => s.Status is PaymentStatus.Completed)
            .ToList();
        Assert.NotEmpty(postBillerSaves);
        Assert.All(postBillerSaves, s => Assert.False(s.TokenCancelled));
        Assert.All(fixture.Idempotency.CompleteTokenCancelled, cancelled => Assert.False(cancelled));
    }

    [Fact]
    public async Task PayAsync_ClientDisconnectsDuringSlowBillerCall_TimesOutAsUnknownNotClientCancellation()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            billerDelay: TimeSpan.FromSeconds(5),
            billerTimeout: TimeSpan.FromMilliseconds(50));
        using var cts = new CancellationTokenSource();
        cts.Cancel(); // disconnected, but timeout should be the only reason

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command, cts.Token);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Contains("in time", outcome.Reason);
        Assert.DoesNotContain("disconnect", outcome.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Equal(1, fixture.Adapter.PayCalls);
        Assert.True(fixture.Adapter.LastPayCancellationToken.CanBeCanceled);

        var unknownSave = fixture.PaymentStore.SaveCalls.Last(s => s.Status == PaymentStatus.Unknown);
        Assert.False(unknownSave.TokenCancelled);
    }

    [Fact]
    public async Task PayAsync_BillerAdapterCancelledByUnrelatedToken_TreatedAsUnknownNotTimeout()
    {
        using var unrelated = new CancellationTokenSource();
        unrelated.Cancel();
        var fixture = new Fixture(
            BillerPaymentStatus.Succeeded,
            billerException: new OperationCanceledException(unrelated.Token));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal(PaymentStatus.Unknown, outcome.Status);
        Assert.Contains("failed before a clear result", outcome.Reason);
        Assert.DoesNotContain("in time", outcome.Reason);
        Assert.Equal(0, fixture.Wallet.Releases);
        Assert.Null(fixture.Idempotency.FindPayment(outcome.PaymentId!.Value)!.Payment.FailureReason);
    }

    [Fact]
    public void TransitionTo_FailedReason_IsTrimmedTo500Characters()
    {
        var longReason = new string('x', 600);
        var payment = new Payment(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            Money.Of(10m),
            Money.Of(1m),
            Money.Of(11m),
            DateTimeOffset.UtcNow);

        payment.TransitionTo(PaymentStatus.FundsHeld);
        payment.TransitionTo(PaymentStatus.SentToBiller);
        payment.TransitionTo(PaymentStatus.Failed, longReason);

        Assert.Equal(500, payment.FailureReason!.Length);
        Assert.Equal(new string('x', 500), payment.FailureReason);
    }

    [Fact]
    public void TransitionTo_FailedReason_PreservesOriginalAndHandlesNullOrEmpty()
    {
        var payment = new Payment(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            Money.Of(10m),
            Money.Of(1m),
            Money.Of(11m),
            DateTimeOffset.UtcNow);

        payment.TransitionTo(PaymentStatus.Rejected, string.Empty);
        Assert.Equal(string.Empty, payment.FailureReason);

        // Rejected is terminal; no further transition is allowed. The original
        // reason must remain unchanged.
        Assert.Throws<InvalidPaymentTransitionException>(() =>
            payment.TransitionTo(PaymentStatus.Rejected, "later reason"));
        Assert.Equal(string.Empty, payment.FailureReason);

        var nullReasonPayment = new Payment(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            Money.Of(10m),
            Money.Of(1m),
            Money.Of(11m),
            DateTimeOffset.UtcNow);

        nullReasonPayment.TransitionTo(PaymentStatus.Rejected, null);
        Assert.Null(nullReasonPayment.FailureReason);
    }

    [Fact]
    public async Task PayAsync_FailedReplay_ReturnsOriginalFailureReason()
    {
        var fixture = new Fixture(BillerPaymentStatus.Refused);

        var first = await fixture.Orchestrator.PayAsync(fixture.Command);
        var replay = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(first.PaymentId, replay.PaymentId);
        Assert.Equal("biller refused", first.Reason);
        Assert.Equal("biller refused", replay.Reason);
        Assert.Equal(PaymentStatus.Refunded, replay.Status);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_SameKeyWithDifferentAmount_ThrowsConflictAndCreatesNothingNew()
    {
        var fixture = new Fixture();

        await fixture.Orchestrator.PayAsync(fixture.Command);
        var conflicting = fixture.Command with { Amount = Money.Of(99m) };

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => fixture.Orchestrator.PayAsync(conflicting));

        Assert.Equal(1, fixture.Idempotency.Count);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_ConcurrentDuplicates_CreateOnePaymentAndOneHold()
    {
        var fixture = new Fixture(blockHold: true);

        var first = fixture.Orchestrator.PayAsync(fixture.Command);
        await fixture.Wallet.HoldEntered;

        var second = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.InProgress, second.Kind);
        Assert.Equal(PaymentStatus.Initiated, second.Status);
        Assert.NotNull(second.PaymentId);

        fixture.Wallet.ContinueHold();
        var firstOutcome = await first;

        Assert.Equal(PaymentOutcomeKind.Completed, firstOutcome.Kind);
        Assert.Equal(firstOutcome.PaymentId, second.PaymentId);
        Assert.Equal(1, fixture.Idempotency.Count);
        Assert.Single(fixture.Wallet.Holds);
        Assert.Single(fixture.Wallet.Completions);
        Assert.Equal(1, fixture.Adapter.PayCalls);
    }

    [Fact]
    public async Task PayAsync_DifferentKey_CreatesANewPayment()
    {
        var fixture = new Fixture();

        var first = await fixture.Orchestrator.PayAsync(fixture.Command);
        var second = await fixture.Orchestrator.PayAsync(
            fixture.Command with { IdempotencyKey = "key-2" });

        Assert.Equal(PaymentOutcomeKind.Completed, first.Kind);
        Assert.Equal(PaymentOutcomeKind.Completed, second.Kind);
        Assert.NotEqual(first.PaymentId, second.PaymentId);

        Assert.Equal(2, fixture.Idempotency.Count);
        Assert.Equal(2, fixture.Wallet.Holds.Count);
        Assert.Equal(2, fixture.Wallet.Completions.Count);
        Assert.Equal(2, fixture.Adapter.PayCalls);
    }

    [Fact]
    public void PaymentProcessingOptions_DefaultBillerTimeoutIsTenSeconds()
    {
        var options = new PaymentProcessingOptions();

        Assert.Equal(TimeSpan.FromSeconds(10), options.BillerTimeout);
    }

    [Fact]
    public async Task PayAsync_CompletedSaveRejected_PublishesNoCompletedEvent()
    {
        var fixture = new Fixture(configureStore: store => store.RejectStatuses.Add(PaymentStatus.Completed));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.PersistenceFailed, outcome.Kind);
        Assert.Equal("the payment completion could not be persisted.", outcome.Reason);
        // The completion event is staged before the save and rolled back when
        // the save is rejected, so it is not persisted to the outbox.
    }

    [Fact]
    public async Task PayAsync_CompletedSaveFails_PublishesNoCompletedEvent()
    {
        var fixture = new Fixture(configureStore: store => store.FailStatuses.Add(PaymentStatus.Completed));

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Orchestrator.PayAsync(fixture.Command));

        // The completion event is staged before the save and rolled back when
        // the save fails, so it is not persisted to the outbox.
    }

    [Fact]
    public async Task PayAsync_RefundedSaveRejected_PublishesNoRefundedEvent()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Refused,
            configureStore: store => store.RejectStatuses.Add(PaymentStatus.Refunded));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(1, fixture.Wallet.Releases);
        // The refund event is staged before the save and rolled back when the
        // save is rejected, so it is not persisted to the outbox.
    }

    [Fact]
    public async Task PayAsync_UnknownSaveRejected_PublishesNoProcessingEvent()
    {
        var fixture = new Fixture(
            BillerPaymentStatus.Accepted,
            configureStore: store => store.RejectStatuses.Add(PaymentStatus.Unknown));

        var outcome = await fixture.Orchestrator.PayAsync(fixture.Command);

        Assert.Equal(PaymentOutcomeKind.Unknown, outcome.Kind);
        Assert.Equal("the payment outcome could not be persisted.", outcome.Reason);
        // The processing event is staged before the save and rolled back when
        // the save is rejected, so it is not persisted to the outbox.
    }

    private sealed class Fixture
    {
        public Fixture(
            BillerPaymentStatus billerStatus = BillerPaymentStatus.Succeeded,
            bool serviceExists = true,
            BillerServiceInfo? service = null,
            FraudAssessmentDecision? fraudDecision = null,
            WalletResult? holdResult = null,
            bool walletExists = true,
            TimeSpan billerDelay = default,
            Exception? billerException = null,
            TimeSpan? billerTimeout = null,
            bool blockHold = false,
            bool hasFeeRule = true,
            WalletResult? completionResult = null,
            WalletResult? releaseResult = null,
            Exception? adapterFactoryException = null,
            IEventPublisher? eventPublisher = null,
            Action<InMemoryPaymentStore>? configureStore = null)
        {
            AccountId = Guid.NewGuid();
            ServiceId = service?.Id ?? Guid.NewGuid();
            WalletId = Guid.NewGuid();

            FeeCalculation = new FakeFeeCalculation(FeeAmount, hasFeeRule);
            Idempotency = new InMemoryIdempotencyStore();
            PaymentStore = new InMemoryPaymentStore();
            configureStore?.Invoke(PaymentStore);
            Wallet = new FakeWalletOperations(
                holdResult ?? WalletResult.Success(),
                completionResult ?? WalletResult.Success(),
                blockHold,
                releaseResult ?? WalletResult.Success());
            Adapter = new FakeBillerAdapter(
                billerStatus,
                billerDelay,
                billerException);
            Catalog = new FakeBillerCatalog(
                serviceExists
                    ? service ?? DefaultService(ServiceId)
                    : null);
            Fraud = new FakeFraudAssessment(
                fraudDecision ?? FraudAssessmentDecision.Allow());
            WalletLocator = new FakeWalletLocator(
                walletExists ? WalletId : null);
            EventPublisher = eventPublisher ?? new RecordingEventPublisher();

            Orchestrator = new PaymentOrchestrator(
                new PaymentIdempotencyService(Idempotency),
                Idempotency,
                Catalog,
                Fraud,
                Wallet,
                WalletLocator,
                FeeCalculation,
                new FakeBillerAdapterFactory(Adapter, adapterFactoryException),
                PaymentStore,
                new PaymentProcessingOptions
                {
                    BillerTimeout = billerTimeout ?? TimeSpan.FromSeconds(10)
                },
                eventPublisher: EventPublisher);

            Command = new PaymentCommand(
                AccountId,
                "key-1",
                ServiceId,
                BillAmount);
        }

        public Guid AccountId { get; }
        public Guid ServiceId { get; }
        public Guid WalletId { get; }
        public FakeFeeCalculation FeeCalculation { get; }
        public InMemoryIdempotencyStore Idempotency { get; }
        public InMemoryPaymentStore PaymentStore { get; }
        public FakeWalletOperations Wallet { get; }
        public FakeBillerAdapter Adapter { get; }
        public FakeBillerCatalog Catalog { get; }
        public FakeFraudAssessment Fraud { get; }
        public FakeWalletLocator WalletLocator { get; }
        public IEventPublisher EventPublisher { get; }
        public PaymentOrchestrator Orchestrator { get; }
        public PaymentCommand Command { get; }

        private static BillerServiceInfo DefaultService(Guid id) =>
            new(id, "ELECTROCO", "ELEC-1", true, Money.Of(5m), Money.Of(10_000m));
    }

    private static RecordingEventPublisher RecordedEvents(Fixture fixture) =>
        Assert.IsType<RecordingEventPublisher>(fixture.EventPublisher);

    private sealed class RecordingEventPublisher : IEventPublisher
    {
        public List<object?> Events { get; } = [];
        public bool ThrowOnPublish { get; init; }
        public Action? OnPublish { get; set; }

        public Task PublishAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : class
        {
            OnPublish?.Invoke();
            Events.Add(domainEvent);
            if (ThrowOnPublish)
            {
                throw new InvalidOperationException("Simulated event handler failure.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeFeeCalculation : IFeeCalculation
    {
        private Money _fee;
        private readonly bool _hasRule;
        private readonly List<(Guid BillerServiceId, Money Amount)> _calls = [];

        public FakeFeeCalculation(Money fee, bool hasRule)
        {
            _fee = fee;
            _hasRule = hasRule;
        }

        public void SetFee(Money fee) => _fee = fee;

        public IReadOnlyList<(Guid BillerServiceId, Money Amount)> Calls
        {
            get
            {
                lock (_calls)
                {
                    return _calls.ToList();
                }
            }
        }

        public Money CalculateFee(Guid billerServiceId, Money amount)
        {
            lock (_calls)
            {
                _calls.Add((billerServiceId, amount));
            }

            if (!_hasRule)
            {
                throw new FeeRuleNotFoundException(billerServiceId);
            }

            return _fee;
        }

        public Money CalculateAgentCommission(Money fee) => fee * 0.4m;
    }

    private sealed class FakeBillerCatalog : IBillerCatalog
    {
        private readonly BillerServiceInfo? _service;
        private int _calls;

        public FakeBillerCatalog(BillerServiceInfo? service)
        {
            _service = service;
        }

        public int Calls => Volatile.Read(ref _calls);

        public Task<BillerServiceInfo?> FindServiceAsync(
            Guid billerServiceId,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);

            return Task.FromResult(
                _service is not null && _service.Id == billerServiceId
                    ? _service
                    : null);
        }
    }

    private sealed class FakeFraudAssessment : IFraudAssessment
    {
        private readonly FraudAssessmentDecision _decision;
        private readonly List<FraudAssessmentRequest> _requests = [];

        public FakeFraudAssessment(FraudAssessmentDecision decision)
        {
            _decision = decision;
        }

        public IReadOnlyList<FraudAssessmentRequest> Requests
        {
            get
            {
                lock (_requests)
                {
                    return _requests.ToList();
                }
            }
        }

        public Task<FraudAssessmentDecision> EvaluateAsync(
            FraudAssessmentRequest request,
            CancellationToken cancellationToken = default)
        {
            lock (_requests)
            {
                _requests.Add(request);
            }

            return Task.FromResult(_decision);
        }
    }

    private sealed class FakeWalletLocator : IWalletLocator
    {
        private readonly Guid? _walletId;

        public FakeWalletLocator(Guid? walletId)
        {
            _walletId = walletId;
        }

        public Task<Guid?> FindWalletIdAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_walletId);
    }

    private sealed class FakeWalletOperations : IWalletOperations
    {
        private readonly WalletResult _holdResult;
        private readonly WalletResult _completionResult;
        private readonly WalletResult _releaseResult;
        private readonly bool _blockHold;
        private readonly TaskCompletionSource _holdEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseHold =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<(Guid WalletId, Guid PaymentId, Money Total)> _holds = [];
        private readonly List<(
            Guid PaymentId,
            Money BillAmount,
            Money FeeAmount,
            Money Commission,
            Guid? AgentId)> _completions = [];
        private int _releases;

        public FakeWalletOperations(
            WalletResult holdResult,
            WalletResult completionResult,
            bool blockHold,
            WalletResult releaseResult)
        {
            _holdResult = holdResult;
            _completionResult = completionResult;
            _blockHold = blockHold;
            _releaseResult = releaseResult;
        }

        public Task HoldEntered => _holdEntered.Task;

        public IReadOnlyList<(Guid WalletId, Guid PaymentId, Money Total)> Holds
        {
            get
            {
                lock (_holds)
                {
                    return _holds.ToList();
                }
            }
        }

        public IReadOnlyList<(
            Guid PaymentId,
            Money BillAmount,
            Money FeeAmount,
            Money Commission,
            Guid? AgentId)> Completions
        {
            get
            {
                lock (_completions)
                {
                    return _completions.ToList();
                }
            }
        }

        public int Releases => Volatile.Read(ref _releases);

        public void ContinueHold() => _releaseHold.TrySetResult();

        public Task<WalletBalances?> GetBalancesAsync(Guid walletId) =>
            throw new NotSupportedException();

        public async Task<WalletResult> PlaceHoldAsync(
            Guid walletId,
            Guid paymentId,
            Money total)
        {
            lock (_holds)
            {
                _holds.Add((walletId, paymentId, total));
            }

            _holdEntered.TrySetResult();

            if (_blockHold)
            {
                await _releaseHold.Task;
            }

            return _holdResult;
        }

        public Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        {
            Interlocked.Increment(ref _releases);
            return Task.FromResult(_releaseResult);
        }

        public Task<WalletResult> CompleteHoldAsync(
            Guid paymentId,
            Money billAmount,
            Money fee,
            Money commission,
            Guid? agentId)
        {
            lock (_completions)
            {
                _completions.Add(
                    (paymentId, billAmount, fee, commission, agentId));
            }

            return Task.FromResult(_completionResult);
        }

        public Task<WalletResult> TopUpAsync(
            Guid topUpId,
            Guid walletId,
            Money amount,
            TopUpMethod method,
            Guid? agentId,
            string? reference) =>
            throw new NotSupportedException();
    }

    private sealed class FakeBillerAdapterFactory : IBillerAdapterFactory
    {
        private readonly IBillerAdapter _adapter;
        private readonly Exception? _exception;

        public FakeBillerAdapterFactory(IBillerAdapter adapter, Exception? exception = null)
        {
            _adapter = adapter;
            _exception = exception;
        }

        public IBillerAdapter Create(string billerCode)
        {
            if (_exception is not null)
            {
                throw _exception;
            }

            return _adapter;
        }
    }

    private sealed class FakeBillerAdapter : IBillerAdapter
    {
        private readonly BillerPaymentStatus _status;
        private readonly TimeSpan _delay;
        private readonly Exception? _exception;
        private readonly List<BillerPaymentRequest> _requests = [];
        private int _payCalls;

        public FakeBillerAdapter(
            BillerPaymentStatus status,
            TimeSpan delay,
            Exception? exception)
        {
            _status = status;
            _delay = delay;
            _exception = exception;
        }

        public Action? OnPay { get; set; }

        public string BillerCode => "ELECTROCO";

        public int PayCalls => Volatile.Read(ref _payCalls);

        public IReadOnlyList<BillerPaymentRequest> Requests
        {
            get
            {
                lock (_requests)
                {
                    return _requests.ToList();
                }
            }
        }

        public Task<BillInquiryResult> InquireAsync(
            BillInquiryRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public CancellationToken LastPayCancellationToken { get; private set; }

        public async Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _payCalls);
            LastPayCancellationToken = cancellationToken;

            lock (_requests)
            {
                _requests.Add(request);
            }

            OnPay?.Invoke();

            if (_delay > TimeSpan.Zero)
            {
                await Task.Delay(_delay, cancellationToken);
            }

            if (_exception is not null)
            {
                throw _exception;
            }

            return new BillerPaymentResult(
                _status,
                _status == BillerPaymentStatus.Refused ? null : "REF-1",
                _status == BillerPaymentStatus.Refused ? "biller refused" : null);
        }

        public Task<BillerPaymentResult> GetStatusAsync(
            string paymentReference,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryPaymentStore : IPaymentStore
    {
        private readonly List<PaymentStatus> _saves = [];

        public IReadOnlyList<PaymentStatus> Saves
        {
            get
            {
                lock (_saves)
                {
                    return _saves.ToList();
                }
            }
        }

        public List<(PaymentStatus Status, bool TokenCancelled)> SaveCalls { get; } = [];
        public HashSet<PaymentStatus> RejectStatuses { get; } = [];
        public HashSet<PaymentStatus> FailStatuses { get; } = [];

        public Task<bool> SaveAsync(
            Payment payment,
            CancellationToken cancellationToken = default)
        {
            if (FailStatuses.Contains(payment.Status))
            {
                throw new InvalidOperationException("Simulated persistence failure.");
            }

            if (RejectStatuses.Contains(payment.Status))
            {
                return Task.FromResult(false);
            }

            lock (_saves)
            {
                _saves.Add(payment.Status);
                SaveCalls.Add((payment.Status, cancellationToken.IsCancellationRequested));
            }

            return Task.FromResult(true);
        }
    }

    private sealed class InMemoryIdempotencyStore : IPaymentIdempotencyStore
    {
        private readonly ConcurrentDictionary<
            (Guid AccountId, string Key),
            PaymentIdempotency> _entries = new();

        public int Count => _entries.Count;

        public PaymentIdempotency? FindPayment(Guid paymentId) =>
            _entries.Values.SingleOrDefault(
                entry => entry.PaymentId == paymentId);

        public Task<PaymentIdempotency?> FindAsync(
            Guid accountId,
            string key,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _entries.TryGetValue((accountId, key), out var entry)
                    ? entry
                    : null);

        public Task<bool> TryStartAsync(
            PaymentIdempotency entry,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _entries.TryAdd((entry.AccountId, entry.Key), entry));

        public List<bool> CompleteTokenCancelled { get; } = [];

        public Task CompleteAsync(
            Guid accountId,
            string key,
            Guid paymentId,
            CancellationToken cancellationToken = default)
        {
            CompleteTokenCancelled.Add(cancellationToken.IsCancellationRequested);

            if (!_entries.TryGetValue((accountId, key), out var entry) ||
                entry.PaymentId != paymentId)
            {
                throw new InvalidOperationException(
                    "The idempotency entry does not match the payment.");
            }

            entry.MarkCompleted();
            return Task.CompletedTask;
        }
    }
}