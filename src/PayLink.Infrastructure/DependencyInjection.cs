using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using PayLink.Accounts;
using PayLink.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;

using Microsoft.Extensions.Logging;
using PayLink.Fees;
using PayLink.Infrastructure.Fees;


namespace PayLink.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("PayLink");

        services.AddDbContext<PayLinkDbContext>(options =>
        {
            options.UseNpgsql(connectionString);
        });

        // each request gets its own database connection
        services.AddScoped<IWalletRepository, WalletRepository>();

        // Fees
        services.AddSingleton<TimeProvider>(TimeProvider.System);

        services.AddSingleton<TimeZoneInfo>(
            TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"));

        services.AddSingleton<IFeeStrategyResolver>(sp =>
            new ConfiguredFeeStrategyResolver(
                configuration,
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<TimeZoneInfo>(),
                sp.GetRequiredService<ILogger<ConfiguredFeeStrategyResolver>>()));


        return services;
    }
}