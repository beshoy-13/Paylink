using Paylink.SharedKernel;
namespace PayLink.SharedKernel.Tests;

public class MoneyTests
{
    [Fact]
    public void SetAmount_StoresTheGivenAmount()
    {
        var money = Money.SetAmount(50.1m);

        Assert.Equal(50.1m, money.Amount);
        
    }
}