using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Infrastructure.Fees;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class FeeConfigurationMapping : IEntityTypeConfiguration<FeeConfiguration>
{
    public void Configure(EntityTypeBuilder<FeeConfiguration> builder)
    {
        builder.ToTable("fee_configurations");
        builder.HasKey(configuration => configuration.BillerServiceId);

        builder.Property(configuration => configuration.FixedFee)
            .HasColumnType("numeric(18,2)")
            .IsRequired();

        builder.Property(configuration => configuration.CreatedAt)
            .IsRequired();

        builder.Property(configuration => configuration.UpdatedAt)
            .IsRequired();

        builder.Property(configuration => configuration.Version)
            .IsConcurrencyToken()
            .IsRequired();
    }
}