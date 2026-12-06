namespace PayLink.Fees;

using PayLink.SharedKernel;


/// <summary>
/// One way of turning a bill amount into a service fee. The Strategy pattern: each rule
/// from section 2.6 of the brief is a separate class behind this single method.
/// </summary>
public interface IFeeStrategy
{
    /// <exception cref="ArgumentOutOfRangeException">The amount is zero or negative.</exception>
    Money Calculate(Money amount);
}