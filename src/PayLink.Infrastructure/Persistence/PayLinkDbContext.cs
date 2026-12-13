using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Payments;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Persistence;

// Repository interfaces: owned by their respective modules.
// Repository implementations: Infrastructure.
// DbContext: Infrastructure.
// Entity configurations: respective modules.
public class PayLinkDbContext : DbContext
{
    public PayLinkDbContext(
        DbContextOptions<PayLinkDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Discover entity configurations from each module.
        ApplyModuleConfigurations(modelBuilder);
    }

    private static void ApplyModuleConfigurations(
        ModelBuilder modelBuilder)
    {
        // Module configurations will be registered here.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AccountsModule).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentsModule).Assembly);
    }

    protected override void ConfigureConventions(
    ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder
            .Properties<Money>()
            .HaveConversion<MoneyConverter>();
    }
}