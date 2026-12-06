namespace PayLink.Fees;

/// <summary>
/// Makes the fee 0.00 between two dates (both inclusive, as Cairo calendar days) and otherwise
/// delegates to the regular strategy. It wraps another strategy instead of replacing it, so the
/// promotion can sit on top of any rule and be removed without touching that rule.
/// </summary>
public sealed class PromotionFeeStrategy : IFeeStrategy
{
    private readonly IFeeStrategy _regular;
    private readonly DateOnly _start;
    private readonly DateOnly _end;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;

    public PromotionFeeStrategy(IFeeStrategy regular, DateOnly start, DateOnly end, TimeProvider clock, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(regular);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(zone);

        if (end < start)
        {
            throw new ArgumentException("The promotion end date must not be before its start date.", nameof(end));
        }

        _regular = regular;
        _start = start;
        _end = end;
        _clock = clock;
        _zone = zone;
    }

    public decimal Calculate(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _zone).DateTime);
        bool isActive = today >= _start && today <= _end;

        return isActive ? 0.00m : _regular.Calculate(amount);
    }
}