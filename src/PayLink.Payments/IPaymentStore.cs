namespace PayLink.Payments;

/// <summary>
/// Persistence boundary for a payment's life-cycle state. The orchestration
/// saves after each transition so the stored status matches the last side
/// effect that happened.
/// </summary>
public interface IPaymentStore
{
    /// <summary>
    /// Saves the payment state. Returns false when the update was rejected
    /// because of a concurrency or ownership conflict. Other persistence
    /// failures throw.
    /// </summary>
    Task<bool> SaveAsync(
        Payment payment,
        CancellationToken cancellationToken = default);
}