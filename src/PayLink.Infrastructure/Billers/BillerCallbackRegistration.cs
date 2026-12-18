using Microsoft.Extensions.DependencyInjection;

using PayLink.BillerIntegration;
using PayLink.Infrastructure.Repositories;

namespace PayLink.Infrastructure.Billers;

public static class BillerCallbackRegistration
{
    public static IServiceCollection AddBillerCallbacks(this IServiceCollection services)
    {
        services.AddScoped<IBillerCallbackStore, EfBillerCallbackStore>();

        return services;
    }
}