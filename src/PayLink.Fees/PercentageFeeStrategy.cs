namespace PayLink.Fees;

/// <summary>A percentage of the amount with a minimum fee (mobile top-up: 1.5%, minimum 1.00 EGP).</summary>
public sealed class PercentageFeeStrategy : IFeeStrategy
{
    private readonly decimal _rate;
    private readonly decimal _minimumFee;

    /// <param name="rate">A fraction between 0 and 1: 1.5% is <c>0.015</c>.</param>
    public PercentageFeeStrategy(decimal rate, decimal minimumFee)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate, nameof(rate));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, 1m, nameof(rate));
        FeeMath.ThrowIfNotMoney(minimumFee, nameof(minimumFee));

        _rate = rate;
        _minimumFee = minimumFee;
    }

    public decimal Calculate(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        // Round first (half away from zero), then apply the minimum (decision 24).
        decimal rounded = FeeMath.Round(amount * _rate);
        return Math.Max(rounded, _minimumFee);
    }
}