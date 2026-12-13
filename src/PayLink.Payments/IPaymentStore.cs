namespace PayLink.Payments;

/// <summary>Persistence boundary for payments, owned by this module.</summary>
public interface IPaymentStore
{
    /// <summary>Stores the current state and details of the payment.</summary>
    Task SaveAsync(Payment payment, CancellationToken cancellationToken = default);

    /// <summary>Returns null when the payment does not exist.</summary>
    Task<Payment?> FindAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default);
}