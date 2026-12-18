using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using PayLink.Reconciliation;

namespace PayLink.Api.Infrastructure;

public static class ReconciliationModule
{
    public static IServiceCollection AddReconciliationModule(this IServiceCollection services)
    {
        services.Replace(
            ServiceDescriptor.Scoped<IReconciliation, ReconciliationService>());
        services.AddScoped<IPaymentReconciliationStatePort, PaymentReconciliationStateAdapter>();

        return services;
    }
}