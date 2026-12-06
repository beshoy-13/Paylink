using PayLink.SharedKernel;

namespace PayLink.Fees.Tests;

[Trait("Requirement", "US-22")]
public class TieredFeeStrategyTests
{
    public static TheoryData<Money, Money> Quotes => new()
    {
        { Money.Of(5.00m), Money.Of(2.00m) },
        { Money.Of(199.99m), Money.Of(2.00m) },
        { Money.Of(200.00m), Money.Of(2.00m) },
        { Money.Of(200.01m), Money.Of(4.00m) },
        { Money.Of(10000.00m), Money.Of(4.00m) }
    };

    private static TieredFeeStrategy InternetStrategy()
    {
        return new TieredFeeStrategy(
        [
            new FeeTier(Money.Of(200.00m), Money.Of(2.00m)),
            new FeeTier(null, Money.Of(4.00m))
        ]);
    }

    [Theory]
    [MemberData(nameof(Quotes))]
    public void Picks_the_tier_that_contains_the_amount(Money amount, Money expectedFee)
    {
        Assert.Equal(expectedFee, InternetStrategy().Calculate(amount));
    }

    [Fact]
    public void Supports_more_than_two_tiers()
    {
        TieredFeeStrategy strategy = new(
        [
            new FeeTier(Money.Of(100.00m), Money.Of(1.00m)),
            new FeeTier(Money.Of(200.00m), Money.Of(2.00m)),
            new FeeTier(null, Money.Of(4.00m))
        ]);

        Assert.Equal(Money.Of(2.00m), strategy.Calculate(Money.Of(150.00m)));
    }

    [Fact]
    public void Rejects_a_zero_or_negative_amount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => InternetStrategy().Calculate(Money.Zero));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => InternetStrategy().Calculate(Money.Of(-1m)));
    }

    [Fact]
    public void Rejects_an_empty_tier_list()
    {
        Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy([]));
    }

    [Fact]
    public void Rejects_a_last_tier_that_has_an_upper_limit()
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new TieredFeeStrategy([new FeeTier(Money.Of(200m), Money.Of(2m))]));
    }

    [Fact]
    public void Rejects_an_open_ended_tier_that_is_not_last()
    {
        Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
        [
            new FeeTier(null, Money.Of(2m)),
            new FeeTier(null, Money.Of(4m))
        ]));
    }

    [Fact]
    public void Rejects_limits_that_are_not_strictly_ascending()
    {
        Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
        [
            new FeeTier(Money.Of(200m), Money.Of(2m)),
            new FeeTier(Money.Of(100m), Money.Of(3m)),
            new FeeTier(null, Money.Of(4m))
        ]));
    }

    [Fact]
    public void Rejects_two_tiers_with_the_same_limit()
    {
        Assert.ThrowsAny<ArgumentException>(() => new TieredFeeStrategy(
        [
            new FeeTier(Money.Of(200m), Money.Of(2m)),
            new FeeTier(Money.Of(200m), Money.Of(3m)),
            new FeeTier(null, Money.Of(4m))
        ]));
    }

    [Fact]
    public void Rejects_a_negative_tier_fee()
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new TieredFeeStrategy([new FeeTier(null, Money.Of(-2m))]));
    }
}
