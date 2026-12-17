using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Catalog;
using PayLink.Payments;

namespace PayLink.Infrastructure.Billers;

public static class CatalogRegistration
{
    public static IServiceCollection AddBillerCatalog(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(CatalogConfiguration.Load(configuration));
        services.AddScoped<IBillerCatalog, BillerCatalogAdapter>();

        return services;
    }
}