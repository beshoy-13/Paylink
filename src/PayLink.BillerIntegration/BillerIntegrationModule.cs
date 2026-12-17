using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PayLink.BillerIntegration;

public static class BillerIntegrationModule
{
    public static IServiceCollection AddBillerIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        Uri electroCoUrl = BaseUrl(configuration, "ElectroCo");

        services.AddHttpClient<ElectroCoAdapter>(client => client.BaseAddress = electroCoUrl);
        services.AddTransient<IBillerAdapter>(provider => provider.GetRequiredService<ElectroCoAdapter>());

        services.AddScoped<IBillerAdapterFactory, BillerAdapterFactory>();

        return services;
    }

    private static Uri BaseUrl(IConfiguration configuration, string biller)
    {
        string key = $"Billers:{biller}:BaseUrl";

        return new Uri(configuration[key] ?? throw new InvalidOperationException($"Configuration value '{key}' is missing."));
    }
}