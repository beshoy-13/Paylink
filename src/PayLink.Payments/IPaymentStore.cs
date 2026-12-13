namespace PayLink.Payments;

/// <summary>
/// Persistence boundary for a payment's life-cycle state. The orchestration
/// saves after each transition so the stored status matches the last side
/// effect that happened.
/// </summary>
public interface IPaymentStore
{
    Task SaveAsync(
        Payment payment,
        CancellationToken cancellationToken = default);
}