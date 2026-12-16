using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Persistence;

public class MoneyConverter : ValueConverter<Money, decimal>
{
    public MoneyConverter()
        : base(
            m => m.Amount,         // c# to database (Money to decimal)
            v => Money.Of(v))      // database to c# (decimal to Money)
    {
    }


}