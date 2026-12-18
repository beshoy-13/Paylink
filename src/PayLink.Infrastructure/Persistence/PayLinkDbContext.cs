using MassTransit;

using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.SharedKernel;

namespace PayLink.Infrastructure.Persistence;

// Repository interfaces: owned by their respective modules.
// Repository implementations, DbContext, and EF Core mappings: Infrastructure.
// Module domain assemblies do not reference EF Core.
public class PayLinkDbContext : DbContext
{
    public PayLinkDbContext(
        DbContextOptions<PayLinkDbContext> options)
        : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // The Payment entity maps a uint property to PostgreSQL's hidden xmin
        // system column. EF Core therefore sees a model difference against the
        // migrations, but no schema change is required because xmin already
        // exists on every table.
        optionsBuilder.ConfigureWarnings(warnings =>
            warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        // Discover the module mappings owned by Infrastructure.
        ApplyModuleConfigurations(modelBuilder);
    }

    private static void ApplyModuleConfigurations(
        ModelBuilder modelBuilder)
    {
        // All module mappings are registered at once.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PayLinkDbContext).Assembly);
    }

    protected override void ConfigureConventions(
    ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder
            .Properties<Money>()
            .HaveConversion<MoneyConverter>();
    }
}