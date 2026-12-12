using PayLink.SharedKernel;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Tests;

public class MoneyConverterTests
{
    [Fact]
    public void MoneyConverter_GivenMoneyType_ReturnItsDecimalValue()
    {
        var amount = Money.Of(10.32m);
        var converter = new MoneyConverter();

        var result = (decimal)converter.ConvertToProvider(amount)!;

        Assert.Equal(10.32m, result);
    }

    [Fact]
    public void MoneyConverter_GivenDecimalType_ReturnAmountInMoneyType()
    {
        var converter = new MoneyConverter();
        var result = (Money)converter.ConvertFromProvider(10.32m)!;
        
        Assert.Equal(Money.Of(10.32m), result);
    }
}