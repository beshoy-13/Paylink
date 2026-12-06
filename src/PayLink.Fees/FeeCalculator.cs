namespace PayLink.Fees;

using PayLink.SharedKernel;


/// <summary>The module's implementation of <see cref="IFeeCalculation"/>.</summary>
public sealed class FeeCalculator : IFeeCalculation
{
    private readonly IFeeStrategyResolver _resolver;
    private readonly decimal _agentCommissionRate;

    /// <param name="agentCommissionRate">A fraction between 0 and 1: 40% is <c>0.40</c>. Comes from configuration (section 2.6).</param>
    public FeeCalculator(IFeeStrategyResolver resolver, decimal agentCommissionRate)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfNegative(agentCommissionRate, nameof(agentCommissionRate));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(agentCommissionRate, 1m, nameof(agentCommissionRate));

        _resolver = resolver;
        _agentCommissionRate = agentCommissionRate;
    }

    public Money CalculateFee(Guid billerServiceId, Money amount)
    {
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));

        IFeeStrategy strategy = _resolver.Resolve(billerServiceId)
            ?? throw new FeeRuleNotFoundException(billerServiceId);

        return strategy.Calculate(amount);
    }

    public Money CalculateAgentCommission(Money fee)
    {
        if (fee < Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(fee));

        return fee * _agentCommissionRate;
    }
}