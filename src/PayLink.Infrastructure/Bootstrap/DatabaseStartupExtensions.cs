using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Persistence;

namespace PayLink.Infrastructure.Bootstrap;

public static class DatabaseStartupExtensions
{
    public static async Task MigrateAndSeedAsync(
        this IServiceProvider services,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("Database:MigrateOnStartup", true))
            return;

        await using var scope = services.CreateAsyncScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<PayLinkDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
            await db.Database.MigrateAsync(cancellationToken);

        await scope.ServiceProvider
            .GetRequiredService<AdminAccountSeeder>()
            .SeedAsync(cancellationToken);
    }
}
