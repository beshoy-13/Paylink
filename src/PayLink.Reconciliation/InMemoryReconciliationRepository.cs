using System.Collections.Concurrent;

namespace PayLink.Reconciliation;

public sealed class InMemoryReconciliationRepository : IReconciliationRepository
{
    private readonly ConcurrentDictionary<(Guid BillerId, string FileHash), SettlementFile> _filesByHash = new();
    private readonly ConcurrentDictionary<Guid, ReconciliationRun> _runsByFileId = new();
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<ReconciliationItem>> _itemsByRunId = new();

    public Task<SettlementFile?> FindFileByHashAsync(
        Guid billerId,
        string fileHash,
        CancellationToken cancellationToken = default)
    {
        _filesByHash.TryGetValue((billerId, fileHash), out SettlementFile? file);
        return Task.FromResult(file);
    }

    public Task<ReconciliationRun?> FindRunByFileIdAsync(
        Guid settlementFileId,
        CancellationToken cancellationToken = default)
    {
        _runsByFileId.TryGetValue(settlementFileId, out ReconciliationRun? run);
        return Task.FromResult(run);
    }

    public Task<ReconciliationRun?> FindRunByIdAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_runsByFileId.Values.FirstOrDefault(run => run.Id == reconciliationRunId));

    public Task<IReadOnlyList<ReconciliationItem>> GetItemsByRunAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ReconciliationItem>>(
            _itemsByRunId.TryGetValue(reconciliationRunId, out IReadOnlyList<ReconciliationItem>? items)
                ? items
                : []);

    public Task SaveAsync(
        SettlementFile file,
        ReconciliationRun run,
        IReadOnlyList<ReconciliationItem> items,
        CancellationToken cancellationToken = default)
    {
        _filesByHash[(file.BillerId, file.FileHash)] = file;
        _runsByFileId[file.Id] = run;
        _itemsByRunId[run.Id] = items.ToList();
        return Task.CompletedTask;
    }

    public Task CommitAuditAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}