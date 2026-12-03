namespace PayLink.SharedKernel;

public readonly record struct Money : IComparable<Money>
{
    public decimal Amount { get; }
    private Money(decimal amount)  => Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static Money Zero { get; } = new(0m);
    public static Money Of(decimal amount) => new Money(amount);

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
    public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount);
    public static Money operator -(Money a) => new(-a.Amount);
    public static Money operator *(Money a, decimal factor) => new(a.Amount * factor);

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);
    public static bool operator <(Money a, Money b) => a.CompareTo(b) < 0;
    public static bool operator >(Money a, Money b) => a.CompareTo(b) > 0;
    public static bool operator <=(Money a, Money b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Money a, Money b) => a.CompareTo(b) >= 0;

    public static Money Sum(IEnumerable<Money> values)
    {
        var total = Zero;
        foreach (var value in values) total += value;
        return total;
    }

}