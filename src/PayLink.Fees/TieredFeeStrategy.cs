namespace PayLink.Fees;

/// <summary>A fee that depends on which band the amount falls in (internet: 2.00 up to 200.00, 4.00 above).</summary>
public sealed class TieredFeeStrategy : IFeeStrategy
{
    private readonly FeeTier[] _tiers;

    /// <param name="tiers">Ordered by ascending limit. Every tier except the last has a limit; the last has none.</param>
    public TieredFeeStrategy(IEnumerable<FeeTier> tiers)
    {
        ArgumentNullException.ThrowIfNull(tiers);

        FeeTier[] copy = tiers.ToArray();

        if (copy.Length == 0)
        {
            throw new ArgumentException("At least one tier is required.", nameof(tiers));
        }

        decimal previousLimit = 0m;

        for (int i = 0; i < copy.Length; i++)
        {
            FeeTier tier = copy[i];
            FeeMath.ThrowIfNotMoney(tier.Fee, nameof(tiers));

            bool isLast = i == copy.Length - 1;

            if (isLast)
            {
                if (tier.UpTo is not null)
                {
                    throw new ArgumentException("The last tier must have no upper limit, otherwise large amounts match no tier.", nameof(tiers));
                }
            }
            else
            {
                if (tier.UpTo is null || tier.UpTo.Value <= previousLimit)
                {
                    throw new ArgumentException("Every tier except the last needs an upper limit, strictly greater than the previous one.", nameof(tiers));
                }

                previousLimit = tier.UpTo.Value;
            }
        }

        _tiers = copy;
    }

    public decimal Calculate(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        foreach (FeeTier tier in _tiers)
        {
            if (tier.UpTo is null || amount <= tier.UpTo.Value)
            {
                return tier.Fee;
            }
        }

        // Unreachable: the constructor guarantees the last tier has no limit.
        throw new InvalidOperationException("No tier matched the amount.");
    }
}