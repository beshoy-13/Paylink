using PayLink.SharedKernel;

namespace PayLink.Fees.Tests;

[Trait("Requirement", "US-22")]
public class FixedFeeStrategyTests
{
    public static TheoryData<Money> ValidAmounts => new()
    {
        Money.Of(5.00m),
        Money.Of(350.00m),
        Money.Of(10000.00m)
    };

    public static TheoryData<Money> NonPositiveAmounts => new()
    {
        Money.Zero,
        Money.Of(-0.01m),
        Money.Of(-350.00m)
    };

    [Theory]
    [MemberData(nameof(ValidAmounts))]
    public void Returns_the_configured_fee_for_any_valid_amount(Money amount)
    {
        FixedFeeStrategy strategy = new(Money.Of(2.50m));

        Assert.Equal(Money.Of(2.50m), strategy.Calculate(amount));
    }

    [Theory]
    [MemberData(nameof(NonPositiveAmounts))]
    public void Rejects_a_zero_or_negative_amount(Money amount)
    {
        FixedFeeStrategy strategy = new(Money.Of(2.50m));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => strategy.Calculate(amount));
    }

    [Fact]
    public void Rejects_a_negative_configured_fee()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new FixedFeeStrategy(Money.Of(-0.01m)));
    }
}