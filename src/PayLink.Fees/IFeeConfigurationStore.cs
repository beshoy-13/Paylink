namespace PayLink.Fees;

public sealed record FeeConfigurationUpdateResult(
    bool Succeeded,
    decimal? OldFee,
    decimal? NewFee,
    string? Error);

public interface IFeeConfigurationStore
{
    Task<FeeConfigurationUpdateResult> UpdateFixedFeeAsync(
        Guid billerServiceId,
        decimal fee,
        Guid? actorAccountId = null,
        CancellationToken cancellationToken = default);
}