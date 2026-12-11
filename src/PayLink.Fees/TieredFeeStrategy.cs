namespace PayLink.Fees;

using PayLink.SharedKernel;

/// <summary>A fee that depends on which band the amount falls in.</summary>
public sealed class TieredFeeStrategy : IFeeStrategy
{
    private readonly FeeTier[] _tiers;

    public TieredFeeStrategy(IEnumerable<FeeTier> tiers)
    {
        ArgumentNullException.ThrowIfNull(tiers);

        FeeTier[] copy = tiers.ToArray();

        if (copy.Length == 0)
            throw new ArgumentException("At least one tier is required.", nameof(tiers));

        Money previousLimit = Money.Zero;

        for (int i = 0; i < copy.Length; i++)
        {
            FeeTier tier = copy[i];

            if (tier.Fee < Money.Zero)
                throw new ArgumentOutOfRangeException(nameof(tiers));

            bool isLast = i == copy.Length - 1;

            if (isLast)
            {
                if (tier.UpTo is not null)
                    throw new ArgumentException(
                        "The last tier must have no upper limit.",
                        nameof(tiers));
            }
            else
            {
                if (tier.UpTo is null || tier.UpTo.Value <= previousLimit)
                    throw new ArgumentException(
                        "Every tier except the last needs an upper limit, strictly greater than the previous one.",
                        nameof(tiers));

                previousLimit = tier.UpTo.Value;
            }
        }

        _tiers = copy;
    }

    public Money Calculate(Money amount)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));

        foreach (FeeTier tier in _tiers)
        {
            if (tier.UpTo is null || amount <= tier.UpTo.Value)
                return tier.Fee;
        }

        throw new InvalidOperationException("No tier matched the amount.");
    }
}