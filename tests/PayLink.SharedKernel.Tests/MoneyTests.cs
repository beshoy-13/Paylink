using PayLink.SharedKernel;
namespace PayLink.SharedKernel.Tests;

public class MoneyTests
{
    [Fact]
    public void Of_StoresTheGivenAmount()
    {
        var money = Money.Of(50.1m);

        Assert.Equal(50.1m, money.Amount);
        
    }

    [Fact]
    public void Of_AmountWithThreeDecimals_RoundsUpToTwoDecimals()
    {
        var money = Money.Of(80.005m);

        Assert.Equal(80.01m, money.Amount);

    }

    [Fact]
    public void Add_TwoAmounts_ReturnsExactSum()
    {
        var result = Money.Of(0.10m) + Money.Of(0.20m);

        Assert.Equal(0.30m, result.Amount);
    }

    [Fact]
    public void Subtract_LargerFromSmaller_ReturnsNegativeMoney()
    {
        var result = Money.Of(30.00m) - Money.Of(100.00m);

        Assert.Equal(-70.00m, result.Amount);
    }

    [Fact]
    public void Negate_PositiveAmount_ReturnsNegativeAmount()
    {
        Assert.Equal(-30.00m, (-Money.Of(30.00m)).Amount);
    }

    [Fact]
    public void GreaterOrEqual_AvailableCoversTotal_IsTrue()
    {
        Assert.True(Money.Of(500.00m) >= Money.Of(352.50m));
    }

    [Fact]
    public void LessOrEqual_ExactlyAtMaximum_IsTrue()
    {
        Assert.True(Money.Of(10000.00m) <= Money.Of(10000.00m));
    }

    [Fact]
    public void LessOrEqual_OneCentOverMaximum_IsFalse()
    {
        Assert.False(Money.Of(10000.01m) <= Money.Of(10000.00m));
    }

    [Fact]
    public void LessThan_SmallerAmount_IsTrue()
    {
        Assert.True(Money.Of(4.99m) < Money.Of(5.00m));
    }

    [Fact]
    public void GreaterThan_OneCentOverMaximum_IsTrue()
    {
        Assert.True(Money.Of(10000.01m) > Money.Of(10000.00m));
    }

    [Fact]
    public void Zero_HasAmountZero()
    {
        Assert.Equal(0.00m, Money.Zero.Amount);
    }

    [Fact]
    public void Default_IsEqualToZero()
    {
        Assert.Equal(Money.Zero, default(Money));
    }

    [Fact]
    public void Multiply_FeeByCommissionRate_ReturnsCommission()
    {
        var commission = Money.Of(2.50m) * 0.40m;

        Assert.Equal(1.00m, commission.Amount);
    }

    [Fact]
    public void Multiply_ResultNeedsRounding_RoundsToTwoDecimals()
    {
        var commission = Money.Of(0.03m) * 0.40m;   // 0.012

        Assert.Equal(0.01m, commission.Amount);
    }

    [Fact]
    public void Multiply_ZeroFee_ReturnsZeroCommission()
    {
        Assert.Equal(0.00m, (Money.Zero * 0.40m).Amount);
    }

    [Fact]
    public void Sum_LedgerEntries_ReturnsBalance()
    {
        var entries = new[] { Money.Of(100.00m), Money.Of(50.00m), Money.Of(-30.00m) };

        Assert.Equal(120.00m, Money.Sum(entries).Amount);
    }

    [Fact]
    public void Sum_NoEntries_ReturnsZero()
    {
        Assert.Equal(Money.Zero, Money.Sum(Array.Empty<Money>()));
    }

    [Fact]
    public void Equality_SameValueDifferentScale_AreEqual()
    {
        Assert.Equal(Money.Of(50.1m), Money.Of(50.10m));
    }
}