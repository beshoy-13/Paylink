using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Persistence;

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

        return services;
    }
}