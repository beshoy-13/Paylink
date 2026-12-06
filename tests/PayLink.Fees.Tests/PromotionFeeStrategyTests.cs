using PayLink.SharedKernel;

namespace PayLink.Fees.Tests;

[Trait("Requirement", "US-22")]
public class PromotionFeeStrategyTests
{
    private static readonly TimeZoneInfo Cairo =
        TimeZoneInfo.CreateCustomTimeZone(
            "cairo-test",
            TimeSpan.FromHours(2),
            "Cairo test",
            "Cairo test");

    private static readonly DateOnly Start = new(2026, 12, 10);
    private static readonly DateOnly End = new(2026, 12, 20);

    public static TheoryData<DateTimeOffset, Money> Instants => new()
    {
        { Utc(2026, 12, 15, 10, 0, 0), Money.Zero },
        { Utc(2026, 12, 9, 22, 0, 0), Money.Zero },
        { Utc(2026, 12, 9, 21, 59, 59), Money.Of(2.50m) },
        { Utc(2026, 12, 20, 21, 59, 59), Money.Zero },
        { Utc(2026, 12, 20, 22, 0, 0), Money.Of(2.50m) }
    };

    private static DateTimeOffset Utc(
        int year, int month, int day,
        int hour, int minute, int second)
    {
        return new DateTimeOffset(
            year, month, day, hour, minute, second, TimeSpan.Zero);
    }

    private static PromotionFeeStrategy CreateStrategy(DateTimeOffset utcNow)
    {
        return new PromotionFeeStrategy(
            new FixedFeeStrategy(Money.Of(2.50m)),
            Start,
            End,
            new FixedTimeProvider(utcNow),
            Cairo);
    }

    [Theory]
    [MemberData(nameof(Instants))]
    public void Charges_nothing_during_the_promotion_and_the_regular_fee_otherwise(
        DateTimeOffset utcNow, Money expectedFee)
    {
        Assert.Equal(expectedFee, CreateStrategy(utcNow).Calculate(Money.Of(350m)));
    }

    [Fact]
    public void Uses_the_regular_strategy_rules_outside_the_promotion()
    {
        PromotionFeeStrategy strategy = new(
            new PercentageFeeStrategy(0.015m, Money.Of(1.00m)),
            Start,
            End,
            new FixedTimeProvider(Utc(2026, 12, 25, 10, 0, 0)),
            Cairo);

        Assert.Equal(Money.Of(1.50m), strategy.Calculate(Money.Of(100m)));
    }

    [Fact]
    public void Still_rejects_an_invalid_amount_during_the_promotion()
    {
        PromotionFeeStrategy strategy = CreateStrategy(
            Utc(2026, 12, 15, 10, 0, 0));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => strategy.Calculate(Money.Zero));
    }

    [Fact]
    public void Accepts_a_one_day_promotion()
    {
        PromotionFeeStrategy strategy = new(
            new FixedFeeStrategy(Money.Of(2.50m)),
            Start,
            Start,
            new FixedTimeProvider(Utc(2026, 12, 10, 10, 0, 0)),
            Cairo);

        Assert.Equal(Money.Zero, strategy.Calculate(Money.Of(350m)));
    }

    [Fact]
    public void Rejects_an_end_date_before_the_start_date()
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new PromotionFeeStrategy(
                new FixedFeeStrategy(Money.Of(2.50m)),
                End,
                Start,
                new FixedTimeProvider(Utc(2026, 12, 15, 10, 0, 0)),
                Cairo));
    }
}
