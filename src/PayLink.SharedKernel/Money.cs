namespace PayLink.SharedKernel;

public readonly record struct Money
{
    public decimal Amount { get; }
    private Money(decimal amount)  => Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static Money Of(decimal amount) => new Money(amount);

    public static Money operator +(Money a, Money b)
    {
        throw new NotImplementedException();
    }

    public static Money operator -(Money a, Money b)
    {
        throw new NotImplementedException();
    }

    public static Money operator -(Money a)
    {
        throw new NotImplementedException();
    }
}