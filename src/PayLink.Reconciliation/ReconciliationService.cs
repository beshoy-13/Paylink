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

        List<ReconciliationItem> items = await MatchAsync(run.Id, records, payLinkPayments, cancellationToken);

        DateTimeOffset completedAt = time.GetUtcNow();
        string reportRef = $"REC-{settlementDate:yyyyMMdd}-{run.Id.ToString("N")[..8].ToUpperInvariant()}";
        file.MarkProcessed(completedAt);
        run.Complete(completedAt, reportRef);

        await repository.SaveAsync(file, run, items, cancellationToken);
        return ReconciliationResult.Success(file, run, items);
    }

    private async Task<List<ReconciliationItem>> MatchAsync(
        Guid runId,
        IReadOnlyList<SettlementRecord> records,
        IReadOnlyList<ReconcilablePayment> payLinkPayments,
        CancellationToken cancellationToken)
    {
        Dictionary<string, ReconcilablePayment> byReference = payLinkPayments.ToDictionary(
            p => p.Reference, StringComparer.Ordinal);
        HashSet<string> seenInFile = new(StringComparer.Ordinal);
        List<ReconciliationItem> items = [];

        foreach (SettlementRecord record in records)
        {
            seenInFile.Add(record.Reference);
            items.Add(await ReconcileListedRecordAsync(
                runId, record, byReference.GetValueOrDefault(record.Reference), cancellationToken));
        }

        foreach (ReconcilablePayment payment in payLinkPayments)
        {
            if (seenInFile.Contains(payment.Reference))
            {
                continue;
            }

            if (await ReconcileAbsentPaymentAsync(runId, payment, cancellationToken) is { } absentItem)
            {
                items.Add(absentItem);
            }
        }

        return items;
    }

    private async Task<ReconciliationItem> ReconcileListedRecordAsync(
        Guid runId,
        SettlementRecord record,
        ReconcilablePayment? payment,
        CancellationToken cancellationToken)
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
            await payments.ConfirmUnknownPaymentAsync(payment.PaymentId, cancellationToken);
            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
                payment.Amount, record.Amount, ReconciliationMatchStatus.UnknownResolvedCompleted,
                Money.Zero, RequiresSupportReview: false, Notes: "Unknown -> Completed");
        }

        return new ReconciliationItem(
            Guid.NewGuid(), runId, payment.PaymentId, record.Reference,
            payment.Amount, record.Amount, ReconciliationMatchStatus.Matched,
            Money.Zero, RequiresSupportReview: false);
    }

    private async Task<ReconciliationItem?> ReconcileAbsentPaymentAsync(
        Guid runId,
        ReconcilablePayment payment,
        CancellationToken cancellationToken)
    {
        if (payment.Status == ReconciliationPaymentStatus.Unknown)
        {
            await payments.FailAndRefundUnknownPaymentAsync(
                payment.PaymentId, "Absent from biller settlement file", cancellationToken);

            return new ReconciliationItem(
                Guid.NewGuid(), runId, payment.PaymentId, payment.Reference,
                payment.Amount, ExternalAmount: null, ReconciliationMatchStatus.UnknownResolvedFailed,
                Difference: null, RequiresSupportReview: false, Notes: "Unknown -> Failed -> Refunded");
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