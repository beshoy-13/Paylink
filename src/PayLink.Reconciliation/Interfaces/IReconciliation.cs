namespace PayLink.Reconciliation;

/// <summary>Public contract of the Reconciliation module (US-32 / FR-26).</summary>
public interface IReconciliation
{
    Task<ReconciliationResult> ReconcileAsync(
        SettlementFileInput input,
        CancellationToken cancellationToken = default);

    Task<ReconciliationRun?> FindRunAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReconciliationItem>> GetItemsAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default);
}

public sealed record SettlementFileInput(
    Guid BillerId,
    string FileName,
    string CsvContent,
    DateOnly? SettlementDate = null);

public sealed record ReconciliationResult(
    bool Succeeded,
    bool IsDuplicate,
    string? Error,
    SettlementFile? File,
    ReconciliationRun? Run,
    IReadOnlyList<ReconciliationItem> Items)
{
    public static ReconciliationResult Success(
        SettlementFile file,
        ReconciliationRun run,
        IReadOnlyList<ReconciliationItem> items) =>
        new(Succeeded: true, IsDuplicate: false, Error: null, file, run, items);

    public static ReconciliationResult Duplicate(
        SettlementFile file,
        ReconciliationRun? run,
        IReadOnlyList<ReconciliationItem> items) =>
        new(Succeeded: true, IsDuplicate: true, Error: null, file, run, items);

    public static ReconciliationResult Failed(string error) =>
        new(Succeeded: false, IsDuplicate: false, Error: error, File: null, Run: null, Items: []);
}