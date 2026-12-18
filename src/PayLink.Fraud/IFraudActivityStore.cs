using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Fraud;

public sealed record FraudAccountSnapshot(
    Guid AccountId,
    VerificationLevel VerificationLevel,
    AccountStatus Status);

public sealed record FraudPaymentActivity(
    Guid AccountId,
    Money Amount,
    PaymentStatus Status,
    DateTimeOffset CreatedAt);

public interface IFraudActivityStore
{
    Task<FraudAccountSnapshot?> GetAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FraudPaymentActivity>> GetPaymentsSinceAsync(
        Guid accountId, DateTimeOffset since, CancellationToken cancellationToken = default);
}