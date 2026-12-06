namespace PayLink.Fees;

/// <summary>The same fee for every amount (electricity and water: 2.50 EGP).</summary>
public sealed class FixedFeeStrategy : IFeeStrategy
{
    private readonly decimal _fee;

    public FixedFeeStrategy(decimal fee)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fee, nameof(fee));

        if (!(value == Math.Round(fee, 2, MidpointRounding.AwayFromZero)))
        {
            throw new ArgumentException("A money value must have at most 2 decimal places.", parameterName);
        }

        _fee = fee;
    }

    public decimal Calculate(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        return _fee;
    }
}