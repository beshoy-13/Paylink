namespace PayLink.Fees;

using PayLink.SharedKernel;

/// <summary>A percentage of the amount with a minimum fee.</summary>
public sealed class PercentageFeeStrategy : IFeeStrategy
{
    private readonly decimal _rate;
    private readonly Money _minimumFee;

    public PercentageFeeStrategy(decimal rate, Money minimumFee)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate, nameof(rate));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, 1m, nameof(rate));

        if (minimumFee < Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(minimumFee));

        _rate = rate;
        _minimumFee = minimumFee;
    }

    public Money Calculate(Money amount)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));

        // Money handles rounding to two decimal places.
        Money calculated = amount * _rate;

        return calculated < _minimumFee ? _minimumFee : calculated;
    }
}