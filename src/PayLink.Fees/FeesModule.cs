namespace PayLink.Fees;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class FeesModule
{
    public static IServiceCollection AddFeesModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        IConfigurationSection fees = configuration.GetSection("Fees");

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IFeeCalculation>(provider => new FeeCalculator(
            provider.GetRequiredService<IFeeStrategyResolver>(),
            fees.GetValue<decimal?>("AgentCommissionRate")
                ?? throw new InvalidOperationException("Fees:AgentCommissionRate is not configured.")));

        return services;
    }
}