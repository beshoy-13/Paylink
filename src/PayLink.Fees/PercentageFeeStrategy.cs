namespace PayLink.Fees;

/// <summary>A percentage of the amount with a minimum fee (mobile top-up: 1.5%, minimum 1.00 EGP).</summary>
public sealed class PercentageFeeStrategy : IFeeStrategy
{
    private readonly decimal _rate;
    private readonly decimal _minimumFee;

    /// <param name="rate">A fraction between 0 and 1: 1.5% is <c>0.015</c>.</param>
    public PercentageFeeStrategy(decimal rate, decimal minimumFee)
    {
        throw new NotImplementedException();
    }

    public decimal Calculate(decimal amount)
    {
        throw new NotImplementedException();
    }
}