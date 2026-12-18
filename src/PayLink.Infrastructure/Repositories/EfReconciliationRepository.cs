using Microsoft.EntityFrameworkCore;

using PayLink.Infrastructure.Persistence;
using PayLink.Reconciliation;

namespace PayLink.Infrastructure.Repositories;

internal sealed class EfReconciliationRepository(PayLinkDbContext db) : IReconciliationRepository
{
    public Task<SettlementFile?> FindFileByHashAsync(
        Guid billerId,
        string fileHash,
        CancellationToken cancellationToken = default) =>
        db.Set<SettlementFile>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                file => file.BillerId == billerId && file.FileHash == fileHash,
                cancellationToken);

    public Task<ReconciliationRun?> FindRunByFileIdAsync(
        Guid settlementFileId,
        CancellationToken cancellationToken = default) =>
        db.Set<ReconciliationRun>()
            .AsNoTracking()
            .SingleOrDefaultAsync(run => run.SettlementFileId == settlementFileId, cancellationToken);

    public Task<ReconciliationRun?> FindRunByIdAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        db.Set<ReconciliationRun>()
            .AsNoTracking()
            .SingleOrDefaultAsync(run => run.Id == reconciliationRunId, cancellationToken);

    public async Task<IReadOnlyList<ReconciliationItem>> GetItemsByRunAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default) =>
        await db.Set<ReconciliationItem>()
            .AsNoTracking()
            .Where(item => item.ReconciliationRunId == reconciliationRunId)
            .OrderBy(item => item.ExternalReference)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

    public async Task SaveAsync(
        SettlementFile file,
        ReconciliationRun run,
        IReadOnlyList<ReconciliationItem> items,
        CancellationToken cancellationToken = default)
    {
        db.Set<SettlementFile>().Add(file);
        db.Set<ReconciliationRun>().Add(run);
        db.Set<ReconciliationItem>().AddRange(items);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task CommitAuditAsync(CancellationToken cancellationToken = default) =>
        db.SaveChangesAsync(cancellationToken);
}