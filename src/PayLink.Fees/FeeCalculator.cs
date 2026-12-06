namespace PayLink.Fees;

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

    public decimal CalculateFee(Guid billerServiceId, decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        IFeeStrategy strategy = _resolver.Resolve(billerServiceId) ?? throw new FeeRuleNotFoundException(billerServiceId);

        return strategy.Calculate(amount);
    }

    public decimal CalculateAgentCommission(decimal fee)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fee);

        return FeeMath.Round(fee * _agentCommissionRate);
    }
}