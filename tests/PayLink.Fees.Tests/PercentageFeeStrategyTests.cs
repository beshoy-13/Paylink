using PayLink.SharedKernel;

namespace PayLink.Fees.Tests;

[Trait("Requirement", "US-22")]
public class PercentageFeeStrategyTests
{
    public static TheoryData<Money, Money> Quotes => new()
    {
        { Money.Of(100.00m), Money.Of(1.50m) },
        { Money.Of(10000.00m), Money.Of(150.00m) },
        { Money.Of(80.00m), Money.Of(1.20m) },
        { Money.Of(100.10m), Money.Of(1.50m) },
        { Money.Of(71.00m), Money.Of(1.07m) },
        { Money.Of(66.00m), Money.Of(1.00m) },
        { Money.Of(50.00m), Money.Of(1.00m) },
        { Money.Of(33.33m), Money.Of(1.00m) },
        { Money.Of(5.00m), Money.Of(1.00m) }
    };

    public static TheoryData<Money> NonPositiveAmounts => new()
    {
        Money.Zero,
        Money.Of(-0.01m)
    };

    [Theory]
    [MemberData(nameof(Quotes))]
    public void Calculates_one_and_a_half_percent_rounded_half_away_from_zero_with_a_minimum(
        Money amount, Money expectedFee)
    {
        PercentageFeeStrategy strategy = new(0.015m, Money.Of(1.00m));

        Assert.Equal(expectedFee, strategy.Calculate(amount));
    }

    [Theory]
    [MemberData(nameof(NonPositiveAmounts))]
    public void Rejects_a_zero_or_negative_amount(Money amount)
    {
        PercentageFeeStrategy strategy = new(0.015m, Money.Of(1.00m));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => strategy.Calculate(amount));
    }

    [Fact]
    public void Rejects_a_rate_written_as_a_percentage_instead_of_a_fraction()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new PercentageFeeStrategy(1.5m, Money.Of(1.00m)));
    }

    [Fact]
    public void Rejects_a_negative_rate()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new PercentageFeeStrategy(-0.015m, Money.Of(1.00m)));
    }

    [Fact]
    public void Rejects_a_negative_minimum_fee()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new PercentageFeeStrategy(0.015m, Money.Of(-1.00m)));
    }
}
