using PayLink.SharedKernel;

namespace PayLink.Reconciliation;

public interface IReconciliationRepository
{
    Task<SettlementFile?> FindFileByHashAsync(
        Guid billerId,
        string fileHash,
        CancellationToken cancellationToken = default);

    Task<ReconciliationRun?> FindRunByFileIdAsync(
        Guid settlementFileId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReconciliationItem>> GetItemsByRunAsync(
        Guid reconciliationRunId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        SettlementFile file,
        ReconciliationRun run,
        IReadOnlyList<ReconciliationItem> items,
        CancellationToken cancellationToken = default);
}

public interface IPaymentReconciliationPort
{
    Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
        Guid billerId,
        DateOnly settlementDate,
        CancellationToken cancellationToken = default);

    Task ConfirmUnknownPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default);

    Task FailAndRefundUnknownPaymentAsync(
        Guid paymentId,
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed record ReconcilablePayment(
    Guid PaymentId,
    Guid AccountId,
    string Reference,
    Money Amount,
    ReconciliationPaymentStatus Status);