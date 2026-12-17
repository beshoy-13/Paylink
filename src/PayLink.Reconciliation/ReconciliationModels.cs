using System.Security.Cryptography;
using System.Text;

using PayLink.SharedKernel;

namespace PayLink.Reconciliation;

public sealed record SettlementRecord(
    string Reference,
    Money Amount,
    string Status,
    DateOnly Date);

public sealed class SettlementFile
{
    private SettlementFile(
        Guid id,
        Guid billerId,
        string fileName,
        string fileHash,
        DateTimeOffset receivedAt)
    {
        Id = id;
        BillerId = billerId;
        FileName = fileName;
        FileHash = fileHash;
        ReceivedAt = receivedAt;
    }

    public Guid Id { get; }
    public Guid BillerId { get; }
    public string FileName { get; }
    public string FileHash { get; }
    public SettlementFileStatus Status { get; private set; } = SettlementFileStatus.Received;
    public DateTimeOffset ReceivedAt { get; }
    public DateTimeOffset? ProcessedAt { get; private set; }

    public static SettlementFile Create(Guid billerId, string fileName, string fileHash, DateTimeOffset receivedAt)
    {
        if (billerId == Guid.Empty)
        {
            throw new ArgumentException("Biller id is required.", nameof(billerId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileHash);

        return new SettlementFile(Guid.NewGuid(), billerId, fileName.Trim(), fileHash, receivedAt);
    }

    public static string ComputeHash(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    public void MarkProcessed(DateTimeOffset at)
    {
        Status = SettlementFileStatus.Processed;
        ProcessedAt = at;
    }

    public void MarkFailed(DateTimeOffset at)
    {
        Status = SettlementFileStatus.Failed;
        ProcessedAt = at;
    }
}

public sealed class ReconciliationRun
{
    private ReconciliationRun(
        Guid id,
        Guid billerId,
        Guid settlementFileId,
        DateTimeOffset startedAt)
    {
        Id = id;
        BillerId = billerId;
        SettlementFileId = settlementFileId;
        StartedAt = startedAt;
    }

    public Guid Id { get; }
    public Guid BillerId { get; }
    public Guid SettlementFileId { get; }
    public DateTimeOffset StartedAt { get; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public ReconciliationRunStatus Status { get; private set; } = ReconciliationRunStatus.Running;
    public string? ReportReference { get; private set; }

    public static ReconciliationRun Start(Guid billerId, Guid settlementFileId, DateTimeOffset startedAt) =>
        new(Guid.NewGuid(), billerId, settlementFileId, startedAt);

    public void Complete(DateTimeOffset at, string reportReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportReference);
        Status = ReconciliationRunStatus.Completed;
        CompletedAt = at;
        ReportReference = reportReference;
    }
}

public sealed record ReconciliationItem(
    Guid Id,
    Guid ReconciliationRunId,
    Guid? PaymentId,
    string ExternalReference,
    Money? InternalAmount,
    Money? ExternalAmount,
    ReconciliationMatchStatus MatchStatus,
    Money? Difference,
    bool RequiresSupportReview,
    string? Notes = null);