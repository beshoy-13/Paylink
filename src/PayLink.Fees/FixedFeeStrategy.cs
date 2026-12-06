namespace PayLink.Fees;

using PayLink.SharedKernel;

/// <summary>The same fee for every amount (electricity and water: 2.50 EGP).</summary>
public sealed class FixedFeeStrategy : IFeeStrategy
{
    private readonly Money _fee;

    public FixedFeeStrategy(Money fee)
    {
        if (fee < Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(fee));

        _fee = fee;
    }

    public Money Calculate(Money amount)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));

        return _fee;
    }
}