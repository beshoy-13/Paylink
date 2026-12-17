using Microsoft.Extensions.Logging;

using PayLink.SharedKernel;

namespace PayLink.Reconciliation;

/// <summary>Matches biller settlement CSV files against PayLink payments (US-32 / FR-26).</summary>
public sealed class ReconciliationService(
    IReconciliationRepository repository,
    IPaymentReconciliationPort payments,
    TimeProvider time,
    ILogger<ReconciliationService> logger) : IReconciliation
{
    public async Task<ReconciliationResult> ReconcileAsync(
        SettlementFileInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.BillerId == Guid.Empty)
        {
            throw new ArgumentException("Biller id is required.", nameof(input));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(input.FileName);

        string fileHash = SettlementFile.ComputeHash(input.CsvContent ?? string.Empty);
        SettlementFile? existingFile = await repository.FindFileByHashAsync(
            input.BillerId, fileHash, cancellationToken);

        if (existingFile is not null)
        {
            ReconciliationRun? existingRun = await repository.FindRunByFileIdAsync(
                existingFile.Id, cancellationToken);
            IReadOnlyList<ReconciliationItem> existingItems = existingRun is not null
                ? await repository.GetItemsByRunAsync(existingRun.Id, cancellationToken)
                : [];

            return ReconciliationResult.Duplicate(existingFile, existingRun, existingItems);
        }

        IReadOnlyList<SettlementRecord> records;
        try
        {
            records = SettlementCsvParser.Parse(input.CsvContent ?? string.Empty);
        }
        catch (FormatException ex)
        {
            logger.LogError(ex, "Failed to parse settlement file {FileName} for biller {BillerId}.", input.FileName, input.BillerId);
            return ReconciliationResult.Failed(ex.Message);
        }

        DateTimeOffset startedAt = time.GetUtcNow();
        DateOnly settlementDate = input.SettlementDate ?? records[0].Date;
        IReadOnlyList<ReconcilablePayment> payLinkPayments = await payments.GetPaymentsForReconciliationAsync(
            input.BillerId, settlementDate, cancellationToken);

        SettlementFile file = SettlementFile.Create(input.BillerId, input.FileName, fileHash, startedAt);
        ReconciliationRun run = ReconciliationRun.Start(input.BillerId, file.Id, startedAt);

        List<ReconciliationItem> items = Match(run.Id, records, payLinkPayments);

        DateTimeOffset completedAt = time.GetUtcNow();
        string reportRef = $"REC-{settlementDate:yyyyMMdd}-{run.Id.ToString("N")[..8].ToUpperInvariant()}";
        file.MarkProcessed(completedAt);
        run.Complete(completedAt, reportRef);

        await repository.SaveAsync(file, run, items, cancellationToken);
        return ReconciliationResult.Success(file, run, items);
    }

    public Task<ReconciliationRun?> FindRunAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        repository.FindRunByIdAsync(reconciliationRunId, cancellationToken);

    public Task<IReadOnlyList<ReconciliationItem>> GetItemsAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        repository.GetItemsByRunAsync(reconciliationRunId, cancellationToken);

    private List<ReconciliationItem> Match(
        Guid runId,
        IReadOnlyList<SettlementRecord> records,
        IReadOnlyList<ReconcilablePayment> payLinkPayments)
    {
        Dictionary<string, ReconcilablePayment> byReference = payLinkPayments.ToDictionary(
            p => p.Reference, StringComparer.Ordinal);
        HashSet<string> seenInFile = new(StringComparer.Ordinal);
        List<ReconciliationItem> items = [];

        foreach (SettlementRecord record in records)
        {
            seenInFile.Add(record.Reference);
            items.Add(ReconcileListedRecord(
                runId, record, byReference.GetValueOrDefault(record.Reference)));
        }

        foreach (ReconcilablePayment payment in payLinkPayments)
        {
            if (seenInFile.Contains(payment.Reference))
            {
                continue;
            }

            if (ReconcileAbsentPayment(runId, payment) is { } absentItem)
            {
                items.Add(absentItem);
            }
        }

        return items;
    }

    private static ReconciliationItem ReconcileListedRecord(
        Guid runId,
        SettlementRecord record,
        ReconcilablePayment? payment)
    {
        if (payment is null)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, PaymentId: null, record.Reference,
                InternalAmount: null, ExternalAmount: record.Amount,
                ReconciliationMatchStatus.UnknownToPayLink, Difference: null,
                RequiresSupportReview: true, Notes: "Reference unknown to PayLink.");
        }

        // Hard case 7: listed by biller, but Failed/Refunded in PayLink -> flag only, never mutate state.
        if (payment.Status is ReconciliationPaymentStatus.Failed or ReconciliationPaymentStatus.Refunded)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
                payment.Amount, record.Amount, ReconciliationMatchStatus.FailedInPayLink,
                payment.Amount - record.Amount, RequiresSupportReview: true,
                Notes: $"Payment is {payment.Status} in PayLink but listed in settlement file.");
        }

        if (payment.Amount != record.Amount)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
                payment.Amount, record.Amount, ReconciliationMatchStatus.AmountMismatch,
                payment.Amount - record.Amount, RequiresSupportReview: true,
                Notes: $"Internal {payment.Amount.Amount:0.00} vs settlement {record.Amount.Amount:0.00}.");
        }

        if (!string.Equals(record.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
                payment.Amount, record.Amount, ReconciliationMatchStatus.StatusMismatch,
                Money.Zero, RequiresSupportReview: true,
                Notes: $"Biller reports status '{record.Status}'.");
        }

        if (payment.Status == ReconciliationPaymentStatus.Unknown)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
                payment.Amount, record.Amount, ReconciliationMatchStatus.StatusMismatch,
                Money.Zero, RequiresSupportReview: true,
                Notes: "Settlement reports Completed while PayLink status is Unknown; no payment state was changed.");
        }

        return new ReconciliationItem(
            Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
            payment.Amount, record.Amount, ReconciliationMatchStatus.Matched,
            Money.Zero, RequiresSupportReview: false);
    }

    private static ReconciliationItem? ReconcileAbsentPayment(
        Guid runId,
        ReconcilablePayment payment)
    {
        if (payment.Status == ReconciliationPaymentStatus.Unknown)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, payment.Reference,
                payment.Amount, ExternalAmount: null, ReconciliationMatchStatus.StatusMismatch,
                Difference: null, RequiresSupportReview: true,
                Notes: "PayLink status is Unknown and the payment is absent from settlement; no payment state was changed.");
        }

        if (payment.Status == ReconciliationPaymentStatus.Completed)
        {
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, payment.Reference,
                payment.Amount, ExternalAmount: null, ReconciliationMatchStatus.MissingInSettlement,
                Difference: null, RequiresSupportReview: true,
                Notes: "Completed in PayLink but absent from settlement file.");
        }

        return null;
    }
}