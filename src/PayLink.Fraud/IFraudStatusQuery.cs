using PayLink.SharedKernel;

namespace PayLink.Fraud;

public interface IFraudStatusQuery
{
    /// <returns>null if the account does not exist.</returns>
    Task<Result<FraudStatus>> GetAsync(Guid accountId, CancellationToken ct = default);
}