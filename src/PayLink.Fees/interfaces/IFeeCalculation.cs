namespace PayLink.Fees;

using PayLink.SharedKernel;


/// <summary>
/// The public contract of the Fees &amp; Commissions module. Other modules depend on this
/// interface only, never on the strategy classes behind it.
/// All amounts are in EGP, exact decimals with at most 2 decimal places.
/// </summary>
public interface IFeeCalculation
{
    /// <summary>
    /// The service fee PayLink charges on a bill of <paramref name="amount"/> (the bill amount, without the fee).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The amount is zero or negative.</exception>
    /// <exception cref="FeeRuleNotFoundException">No fee rule is configured for the biller service.</exception>
    Money CalculateFee(Guid billerServiceId, Money amount);
    /// <summary>
    /// The commission credited to the agent for a payment whose service fee was <paramref name="fee"/>.
    /// PayLink's own fee income is <c>fee - commission</c>; callers must compute it that way so the two parts always add up to the fee.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The fee is negative.</exception>
    Money CalculateAgentCommission(Money fee);
}