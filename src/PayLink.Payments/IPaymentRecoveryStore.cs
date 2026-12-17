namespace PayLink.Payments;

/// <summary>
/// Durable persistence boundary for Unknown-payment recovery. The store owns
/// the atomic claim that lets only one worker resolve a payment at a time.
/// </summary>
public interface IPaymentRecoveryStore
{
    /// <summary>
    /// Returns payments that are due for another recovery step and are not
    /// owned by an active worker.
    /// </summary>
    Task<IReadOnlyList<Guid>> FindDueRecoveryIdsAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Tries to take durable ownership of one payment. Returns null when the
    /// payment is not due, is already resolved, or another worker owns it.
    /// </summary>
    Task<Payment?> TryClaimForRecoveryAsync(
        Guid paymentId,
        Guid claimToken,
        string ownerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves recovery changes only while the caller still owns the claim.
    /// Returns false when ownership was lost.
    /// </summary>
    Task<bool> SaveRecoveryAsync(
        Payment payment,
        Guid claimToken,
        CancellationToken cancellationToken = default);
}