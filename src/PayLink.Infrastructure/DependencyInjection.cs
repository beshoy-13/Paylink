using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using PayLink.Accounts;
using PayLink.Fees;
using PayLink.Infrastructure.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;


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
        services.AddScoped<IPaymentIdempotencyStore, EfPaymentIdempotencyStore>();
        services.AddScoped<IPaymentStore, EfPaymentStore>();

        // Fees
        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton(
            TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"));

        services.AddSingleton<IFeeStrategyResolver>(sp =>
            new ConfiguredFeeStrategyResolver(
                configuration.GetSection("Fees:Services"),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<TimeZoneInfo>(),
                sp.GetRequiredService<ILogger<ConfiguredFeeStrategyResolver>>()));


        return services;
    }
}