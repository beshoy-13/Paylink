using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
namespace PayLink.Accounts;

public static class AccountsModule
{
    public static IServiceCollection AddAccountsModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IWalletOperations, WalletService>();
        services.AddScoped<ICardGateway, SimulatedCardGateway>();
        services.AddScoped<IAccountService, AccountService>(); 
        services.AddSingleton(TimeProvider.System);

        return services;
    }
}