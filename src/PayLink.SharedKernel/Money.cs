namespace Paylink.SharedKernel;

public readonly record struct Money
{
    public decimal Amount { get; }
    private Money(decimal amount)  => Amount = amount;
    public static Money Of(decimal amount) => new Money(amount);
}