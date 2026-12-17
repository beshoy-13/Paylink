
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PayLink.BillerIntegration;

public static class BillerIntegrationModule
{
    public static IServiceCollection AddBillerIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        AddAdapter<ElectroCoAdapter>(services, configuration, "ElectroCo");
        AddAdapter<AquaCoAdapter>(services, configuration, "AquaCo");

        services.AddScoped<IBillerAdapterFactory, BillerAdapterFactory>();

        return services;
    }

    private static void AddAdapter<TAdapter>(IServiceCollection services, IConfiguration configuration, string biller)
        where TAdapter : class, IBillerAdapter
    {
        Uri baseUrl = BaseUrl(configuration, biller);
        string timeoutKey = $"Billers:{biller}:TimeoutSeconds";
        int? timeoutSeconds = configuration.GetValue<int?>(timeoutKey);

        if (timeoutSeconds is <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{timeoutKey}' must be greater than zero.");
        }

        services.AddHttpClient<TAdapter>(client =>
        {
            client.BaseAddress = baseUrl;

            if (timeoutSeconds.HasValue)
            {
                client.Timeout = TimeSpan.FromSeconds(timeoutSeconds.Value);
            }
        });

        services.AddTransient<IBillerAdapter>(provider => provider.GetRequiredService<TAdapter>());
    }

    private static Uri BaseUrl(IConfiguration configuration, string biller)
    {
        string key = $"Billers:{biller}:BaseUrl";

        return new Uri(configuration[key] ?? throw new InvalidOperationException($"Configuration value '{key}' is missing."));
    }
}