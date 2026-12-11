namespace PayLink.Fees;

using PayLink.SharedKernel;

/// <summary>
/// Makes the fee zero between two dates (both inclusive, as Cairo calendar days).
/// Otherwise delegates to the regular strategy.
/// </summary>
public sealed class PromotionFeeStrategy : IFeeStrategy
{
    private readonly IFeeStrategy _regular;
    private readonly DateOnly _start;
    private readonly DateOnly _end;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;

    public PromotionFeeStrategy(
        IFeeStrategy regular,
        DateOnly start,
        DateOnly end,
        TimeProvider clock,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(regular);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(zone);

        if (end < start)
            throw new ArgumentException(
                "The promotion end date must not be before its start date.",
                nameof(end));

        _regular = regular;
        _start = start;
        _end = end;
        _clock = clock;
        _zone = zone;
    }

    public Money Calculate(Money amount)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));

        DateOnly today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _zone).DateTime);

        bool isActive = today >= _start && today <= _end;

        return isActive ? Money.Zero : _regular.Calculate(amount);
    }
}