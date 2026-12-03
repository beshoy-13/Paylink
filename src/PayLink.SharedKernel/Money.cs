namespace PayLink.SharedKernel;

public readonly record struct Money : IComparable<Money>
{
    public decimal Amount { get; }
    private Money(decimal amount)  => Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static Money Of(decimal amount) => new Money(amount);

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
    public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount);
    public static Money operator -(Money a) => new(-a.Amount);

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);
    public static bool operator <(Money a, Money b) => throw new NotImplementedException();
    public static bool operator >(Money a, Money b) => throw new NotImplementedException();
    public static bool operator <=(Money a, Money b) => throw new NotImplementedException();
    public static bool operator >=(Money a, Money b) => throw new NotImplementedException();

}