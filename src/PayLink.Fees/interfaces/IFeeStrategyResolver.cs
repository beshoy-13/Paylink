namespace PayLink.Fees;

/// <summary>
/// The port through which the Fees module finds the strategy configured for a biller service.
/// The real implementation will read the FeeRule and Promotion tables (a later increment);
/// until then the tests use a hand-written fake.
/// </summary>
public interface IFeeStrategyResolver
{
    /// <returns>The strategy for the biller service, or <c>null</c> when no rule is configured.</returns>
    IFeeStrategy? Resolve(Guid billerServiceId);
}