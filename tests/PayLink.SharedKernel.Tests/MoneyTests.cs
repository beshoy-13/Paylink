using Paylink.SharedKernel;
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
}