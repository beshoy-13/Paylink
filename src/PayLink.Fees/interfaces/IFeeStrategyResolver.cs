namespace PayLink.Fees;

/// <summary>
/// The port through which the Fees module finds the strategy configured for a biller service.
/// </summary>
public interface IFeeStrategyResolver
{
    /// <returns>The strategy for the biller service, or <c>null</c> when no rule is configured.</returns>
    IFeeStrategy? Resolve(Guid billerServiceId);
}