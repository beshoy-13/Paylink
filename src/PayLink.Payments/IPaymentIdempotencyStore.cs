namespace PayLink.Payments;

/// <summary>Persistence boundary for account-scoped payment idempotency.</summary>
public interface IPaymentIdempotencyStore
{
    Task<PaymentIdempotency?> FindAsync(
        Guid accountId,
        string key,
        CancellationToken cancellationToken = default);

    // Atomically claims (AccountId, Key) and stores the entry with its payment.
    // Exactly one concurrent caller may return true; losing callers must not
    // persist a second payment. Durable, cross-process enforcement is pending
    // the future shared persistence adapter.
    Task<bool> TryStartAsync(
        PaymentIdempotency entry,
        CancellationToken cancellationToken = default);

    Task CompleteAsync(
        Guid accountId,
        string key,
        Guid paymentId,
        CancellationToken cancellationToken = default);
}