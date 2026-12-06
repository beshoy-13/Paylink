namespace PayLink.Fees;

/// <summary>The same fee for every amount (electricity and water: 2.50 EGP).</summary>
public sealed class FixedFeeStrategy : IFeeStrategy
{
    private readonly decimal _fee;

    public FixedFeeStrategy(decimal fee)
    {
        FeeMath.ThrowIfNotMoney(fee, nameof(fee));
        _fee = fee;
    }

    public decimal Calculate(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        return _fee;
    }
}