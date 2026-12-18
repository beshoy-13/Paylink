namespace PayLink.Payments;

/// <summary>
/// Read boundary for retrieving one payment by its identifier. The API uses
/// this port to build its response without depending on Entity Framework.
/// </summary>
public interface IPaymentQuery
{
    Task<Payment?> FindByIdAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default);
}