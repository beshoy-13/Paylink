namespace PayLink.Fees.Tests;

[Trait("Requirement", "US-22")]
public class FixedFeeStrategyTests
{
    public static TheoryData<decimal> ValidAmounts => new()
    {
        5.00m,
        350.00m,
        10000.00m
    };

    public static TheoryData<decimal> NonPositiveAmounts => new()
    {
        0m,
        -0.01m,
        -350.00m
    };

    [Theory]
    [MemberData(nameof(ValidAmounts))]
    public void Returns_the_configured_fee_for_any_valid_amount(decimal amount)
    {
        FixedFeeStrategy strategy = new(2.50m);

        Assert.Equal(2.50m, strategy.Calculate(amount));
    }

    [Theory]
    [MemberData(nameof(NonPositiveAmounts))]
    public void Rejects_a_zero_or_negative_amount(decimal amount)
    {
        FixedFeeStrategy strategy = new(2.50m);

        Assert.Throws<ArgumentOutOfRangeException>(() => strategy.Calculate(amount));
    }

    [Fact]
    public void Rejects_a_negative_configured_fee()
    {
        Assert.ThrowsAny<ArgumentException>(() => new FixedFeeStrategy(-0.01m));
    }

    [Fact]
    public void Rejects_a_configured_fee_with_more_than_two_decimals()
    {
        Assert.ThrowsAny<ArgumentException>(() => new FixedFeeStrategy(2.505m));
    }
}