using Microsoft.Extensions.DependencyInjection;

namespace PayLink.Accounts;

public static class AccountsApiServiceCollectionExtensions
{
    public static IServiceCollection AddWalletApiServices(this IServiceCollection services)
    {
        services.AddScoped<IWalletService, WalletQueryService>();
        services.AddScoped<ITopUpService, TopUpService>();

        return services;
    }
}