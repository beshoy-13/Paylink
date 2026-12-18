using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PayLink.Payments;

/// <summary>
/// Registers the Payments application services. Persistence, catalog, fraud,
/// fee, wallet and biller adapters are owned and registered by their own
/// modules/infrastructure.
/// </summary>
public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(new PaymentProcessingOptions());
        services.TryAddScoped<PaymentIdempotencyService>();
        services.TryAddScoped<PaymentOrchestrator>();

        return services;
    }
}