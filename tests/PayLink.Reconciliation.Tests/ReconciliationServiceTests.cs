using Microsoft.Extensions.Logging;

using PayLink.SharedKernel;

namespace PayLink.Reconciliation.Tests;

// Acceptance criteria of US-32 (FR-26) including Hard Case 7.
public class ReconciliationServiceTests
{
    private static readonly Guid BillerId = Guid.Parse("b0000000-0000-0000-0000-000000000001");
    private static readonly Guid AccountId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly DateOnly SettlementDate = new(2026, 12, 14);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero));
    private readonly InMemoryReconciliationRepository _repository = new();
    private readonly FakePaymentReconciliationPort _payments = new();
    private readonly FakePaymentReconciliationStatePort _paymentStates;
    private readonly RecordingAuditLogger _audit = new();
    private readonly RecordingLogger<ReconciliationService> _logger = new();
    private readonly ReconciliationService _service;

    public ReconciliationServiceTests()
    {
        _paymentStates = new FakePaymentReconciliationStatePort(_payments);
        _service = new ReconciliationService(
            _repository, _payments, _paymentStates, _audit, _time, _logger);
    }

    // US-32 "Match": R1 in file at 350.00 and Completed at 350.00 -> matched.
    [Fact]
    public async Task Match_CompletedWithMatchingAmount_IsMatched()
    {
        var r1 = AddPayment("R1", 350.00m, ReconciliationPaymentStatus.Completed);

        var result = await RunAsync("R1,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Equal(r1.PaymentId, item.PaymentId);
        Assert.Equal("R1", item.ExternalReference);
        Assert.Equal(Money.Of(350.00m), item.InternalAmount);
        Assert.Equal(Money.Of(350.00m), item.ExternalAmount);
        Assert.Equal(Money.Zero, item.Difference);
        Assert.Equal(ReconciliationMatchStatus.Matched, item.MatchStatus);
        Assert.False(item.RequiresSupportReview);

        var reportEvent = Assert.Single(_audit.Events, audit => audit.EventType == "ReconciliationReportProcessed");
        Assert.Equal(result.Run!.Id, reportEvent.EntityId);
        var paymentEvent = Assert.Single(_audit.Events, audit => audit.EventType == "PaymentMatched");
        Assert.Equal(r1.PaymentId, paymentEvent.EntityId);
        Assert.Equal("Payment", paymentEvent.EntityType);
        Assert.Contains(result.Run.Id.ToString(), paymentEvent.Details);
    }

    // US-32 "Hard case 7": R2 in file but Failed in PayLink -> flagged for support review; state not changed.
    [Fact]
    public async Task HardCase7_InFileButFailedInPayLink_FlaggedAndStateUnchanged()
    {
        var r2 = AddPayment("R2", 350.00m, ReconciliationPaymentStatus.Failed);

        var result = await RunAsync("R2,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Equal(r2.PaymentId, item.PaymentId);
        Assert.Equal(ReconciliationMatchStatus.FailedInPayLink, item.MatchStatus);
        Assert.True(item.RequiresSupportReview);
        Assert.Equal(ReconciliationPaymentStatus.Failed, _payments.Get(r2.PaymentId).Status);
    }

    // US-32 "Hard case 7": also applies when Failed already transitioned to Refunded immediately.
    [Fact]
    public async Task HardCase7_InFileButRefundedInPayLink_FlaggedAndStateUnchanged()
    {
        var r2 = AddPayment("R2", 350.00m, ReconciliationPaymentStatus.Refunded);

        var result = await RunAsync("R2,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Equal(ReconciliationMatchStatus.FailedInPayLink, item.MatchStatus);
        Assert.True(item.RequiresSupportReview);
        Assert.Equal(ReconciliationPaymentStatus.Refunded, _payments.Get(r2.PaymentId).Status);
    }

    // US-32: an Unknown payment listed as Completed resolves through the allowed transition.
    [Fact]
    public async Task UnknownInFile_TransitionsToCompleted()
    {
        var r3 = AddPayment("R3", 350.00m, ReconciliationPaymentStatus.Unknown);

        var result = await RunAsync("R3,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Equal(ReconciliationMatchStatus.UnknownResolvedCompleted, item.MatchStatus);
        Assert.False(item.RequiresSupportReview);
        Assert.Equal(ReconciliationPaymentStatus.Completed, _payments.Get(r3.PaymentId).Status);
        Assert.Contains(_audit.Events, audit =>
            audit.EventType == "PaymentMatched" && audit.EntityId == r3.PaymentId);
    }

    // US-32: an Unknown payment absent from settlement resolves to Failed.
    [Fact]
    public async Task UnknownAbsent_TransitionsToFailed()
    {
        AddPayment("R1", 350.00m, ReconciliationPaymentStatus.Completed);
        var r4 = AddPayment("R4", 120.00m, ReconciliationPaymentStatus.Unknown);

        var result = await RunAsync("R1,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var r4Item = Assert.Single(result.Items, i => i.ExternalReference == "R4");
        Assert.Equal(r4.PaymentId, r4Item.PaymentId);
        Assert.Equal(Money.Of(120.00m), r4Item.InternalAmount);
        Assert.Null(r4Item.ExternalAmount);
        Assert.Equal(ReconciliationMatchStatus.UnknownResolvedFailed, r4Item.MatchStatus);
        Assert.False(r4Item.RequiresSupportReview);
        Assert.Equal(ReconciliationPaymentStatus.Failed, _payments.Get(r4.PaymentId).Status);
        Assert.Contains(_audit.Events, audit =>
            audit.EventType == "PaymentUnmatched" && audit.EntityId == r4.PaymentId);
    }

    // US-32 "Completed, absent": R5 Completed and not listed -> flagged; state not changed.
    [Fact]
    public async Task CompletedAbsent_FlaggedAndStateUnchanged()
    {
        AddPayment("R1", 350.00m, ReconciliationPaymentStatus.Completed);
        var r5 = AddPayment("R5", 200.00m, ReconciliationPaymentStatus.Completed);

        var result = await RunAsync("R1,350.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var r5Item = Assert.Single(result.Items, i => i.ExternalReference == "R5");
        Assert.Equal(r5.PaymentId, r5Item.PaymentId);
        Assert.Equal(Money.Of(200.00m), r5Item.InternalAmount);
        Assert.Null(r5Item.ExternalAmount);
        Assert.Equal(ReconciliationMatchStatus.MissingInSettlement, r5Item.MatchStatus);
        Assert.True(r5Item.RequiresSupportReview);
        Assert.Equal(ReconciliationPaymentStatus.Completed, _payments.Get(r5.PaymentId).Status);
    }

    // US-32 "Amount mismatch": R6 Completed at 350.00, file says 305.00 -> flagged with both amounts.
    [Fact]
    public async Task AmountMismatch_FlaggedWithBothAmounts()
    {
        var r6 = AddPayment("R6", 350.00m, ReconciliationPaymentStatus.Completed);

        var result = await RunAsync("R6,305.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Equal(r6.PaymentId, item.PaymentId);
        Assert.Equal(Money.Of(350.00m), item.InternalAmount);
        Assert.Equal(Money.Of(305.00m), item.ExternalAmount);
        Assert.Equal(Money.Of(45.00m), item.Difference);
        Assert.Equal(ReconciliationMatchStatus.AmountMismatch, item.MatchStatus);
        Assert.True(item.RequiresSupportReview);
    }

    [Fact]
    public async Task UnknownInFileWithAmountMismatch_RemainsUnknown()
    {
        var payment = AddPayment("R6", 350.00m, ReconciliationPaymentStatus.Unknown);

        var result = await RunAsync("R6,305.00,Completed,2026-12-14");

        Assert.Equal(ReconciliationMatchStatus.AmountMismatch, Assert.Single(result.Items).MatchStatus);
        Assert.Equal(ReconciliationPaymentStatus.Unknown, _payments.Get(payment.PaymentId).Status);
    }

    // US-32 "Unknown reference": File lists a reference PayLink lacks -> flagged "unknown to PayLink".
    [Fact]
    public async Task UnknownReference_FlaggedAsUnknownToPayLink()
    {
        var result = await RunAsync("R99,150.00,Completed,2026-12-14");

        Assert.True(result.Succeeded);
        var item = Assert.Single(result.Items);
        Assert.Null(item.PaymentId);
        Assert.Equal("R99", item.ExternalReference);
        Assert.Null(item.InternalAmount);
        Assert.Equal(Money.Of(150.00m), item.ExternalAmount);
        Assert.Equal(ReconciliationMatchStatus.UnknownToPayLink, item.MatchStatus);
        Assert.True(item.RequiresSupportReview);
        Assert.Contains("unknown to PayLink", item.Notes, StringComparison.OrdinalIgnoreCase);
        var unknownEvent = Assert.Single(_audit.Events, audit => audit.EventType == "UnknownPaymentReported");
        Assert.Equal("ReconciliationItem", unknownEvent.EntityType);
        Assert.Contains("R99", unknownEvent.Details);
    }

    // US-32 "Failure (bad file)": File cannot be parsed -> no report, no state change, error logged.
    [Fact]
    public async Task BadFile_NoReportNoStateChangeErrorLogged()
    {
        var r3 = AddPayment("R3", 350.00m, ReconciliationPaymentStatus.Unknown);

        var result = await RunAsync("not,valid");

        Assert.False(result.Succeeded);
        Assert.False(result.IsDuplicate);
        Assert.Null(result.Run);
        Assert.Empty(result.Items);
        Assert.NotNull(result.Error);
        Assert.Equal(ReconciliationPaymentStatus.Unknown, _payments.Get(r3.PaymentId).Status);
        Assert.Contains(_logger.Entries, e => e.Level >= LogLevel.Error);
        var failedEvent = Assert.Single(_audit.Events);
        Assert.Equal("ReconciliationFailed", failedEvent.EventType);
        Assert.Equal("ReconciliationOperation", failedEvent.EntityType);
        Assert.DoesNotContain(_audit.Events, audit => audit.EventType == "ReconciliationReportProcessed");
    }

    // US-32 "Failure (repeat)": Same file processed twice -> no duplicate report entries, no state change.
    [Fact]
    public async Task RepeatFile_NoDuplicateReportEntriesAndNoStateChange()
    {
        var r3 = AddPayment("R3", 350.00m, ReconciliationPaymentStatus.Unknown);
        const string csv =
            "reference,amount,status,date\n" +
            "R3,350.00,Completed,2026-12-14";

        var first = await RunAsync(csv);
        _time.Advance(TimeSpan.FromMinutes(10));
        var second = await RunAsync(csv);

        Assert.True(first.Succeeded);
        Assert.False(first.IsDuplicate);

        Assert.True(second.Succeeded);
        Assert.True(second.IsDuplicate);
        Assert.Equal(first.Run!.Id, second.Run!.Id);
        Assert.Single(second.Items);
        Assert.Equal(ReconciliationPaymentStatus.Completed, _payments.Get(r3.PaymentId).Status);
        Assert.Single(_audit.Events, audit => audit.EventType == "ReconciliationReportProcessed");
        Assert.Single(_audit.Events, audit => audit.EventType == "PaymentMatched");
    }

    [Fact]
    public async Task DailyReport_CombinedScenarios_HandlesAllCasesCorrectly()
    {
        AddPayment("R1", 350.00m, ReconciliationPaymentStatus.Completed);
        AddPayment("R2", 100.00m, ReconciliationPaymentStatus.Failed);
        AddPayment("R3", 250.00m, ReconciliationPaymentStatus.Unknown);
        AddPayment("R4", 120.00m, ReconciliationPaymentStatus.Unknown);
        AddPayment("R5", 200.00m, ReconciliationPaymentStatus.Completed);
        AddPayment("R6", 350.00m, ReconciliationPaymentStatus.Completed);
        AddPayment("R-FAILED-ABSENT", 75.00m, ReconciliationPaymentStatus.Refunded);

        const string csv =
            "reference,amount,status,date\n" +
            "R1,350.00,Completed,2026-12-14\n" +
            "R2,100.00,Completed,2026-12-14\n" +
            "R3,250.00,Completed,2026-12-14\n" +
            "R6,305.00,Completed,2026-12-14\n" +
            "R7,90.00,Completed,2026-12-14";

        var result = await RunAsync(csv);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Run);
        Assert.Equal(ReconciliationRunStatus.Completed, result.Run!.Status);
        Assert.Equal(7, result.Items.Count);
        Assert.Equal(ReconciliationMatchStatus.Matched, Item(result, "R1").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.FailedInPayLink, Item(result, "R2").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.UnknownResolvedCompleted, Item(result, "R3").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.UnknownResolvedFailed, Item(result, "R4").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.MissingInSettlement, Item(result, "R5").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.AmountMismatch, Item(result, "R6").MatchStatus);
        Assert.Equal(ReconciliationMatchStatus.UnknownToPayLink, Item(result, "R7").MatchStatus);
        Assert.DoesNotContain(result.Items, i => i.ExternalReference == "R-FAILED-ABSENT");

        Assert.Single(_audit.Events, audit => audit.EventType == "ReconciliationReportProcessed");
        Assert.Equal(2, _audit.Events.Count(audit => audit.EventType == "PaymentMatched"));
        Assert.Equal(4, _audit.Events.Count(audit => audit.EventType == "PaymentUnmatched"));
        var unknownEvent = Assert.Single(_audit.Events, audit =>
            audit.EventType == "UnknownPaymentReported");
        Assert.Contains("R7", unknownEvent.Details);
        Assert.Contains(result.Run!.Id.ToString(), unknownEvent.Details);
    }


    [Fact]
    public async Task Listed_ButBillerSaysFailed_DoesNotComplete()
    {
        var p = AddPayment("R7", 350.00m, ReconciliationPaymentStatus.Unknown);
        await RunAsync("R7,350.00,Failed,2026-12-14");
        Assert.Equal(ReconciliationPaymentStatus.Unknown, _payments.Get(p.PaymentId).Status);
    }

    private ReconcilablePayment AddPayment(string reference, decimal amount, ReconciliationPaymentStatus status)
    {
        var payment = new ReconcilablePayment(Guid.NewGuid(), AccountId, reference, Money.Of(amount), status);
        _payments.Add(payment);
        return payment;
    }

    private Task<ReconciliationResult> RunAsync(string csv) =>
        _service.ReconcileAsync(new SettlementFileInput(BillerId, "electroco-2026-12-14.csv", csv, SettlementDate));

    private static ReconciliationItem Item(ReconciliationResult result, string reference) =>
        result.Items.Single(i => i.ExternalReference == reference);
}