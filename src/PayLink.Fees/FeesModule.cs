namespace PayLink.Fees;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

public static class FeesModule
{
    public static IServiceCollection AddFeesModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        IConfigurationSection fees = configuration.GetSection("Fees");

        services.TryAddSingleton(TimeProvider.System);

        // services.AddSingleton<IFeeStrategyResolver>(provider => new ConfiguredFeeStrategyResolver(
        //     fees.GetSection("Services"),
        //     provider.GetRequiredService<TimeProvider>(),
        //     TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"),
        //     provider.GetRequiredService<ILogger<ConfiguredFeeStrategyResolver>>()));

        services.AddSingleton<IFeeCalculation>(provider => new FeeCalculator(
            provider.GetRequiredService<IFeeStrategyResolver>(),
            fees.GetValue<decimal?>("AgentCommissionRate")
                ?? throw new InvalidOperationException("Fees:AgentCommissionRate is not configured.")));

        return services;
    }
}