using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Reconciliation;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class ReconciliationItemConfiguration : IEntityTypeConfiguration<ReconciliationItem>
{
    public void Configure(EntityTypeBuilder<ReconciliationItem> builder)
    {
        builder.ToTable("reconciliation_items");
        builder.HasKey(item => item.Id);

        builder.Property(item => item.ReconciliationRunId).IsRequired();
        builder.Property(item => item.ExternalReference).HasMaxLength(255).IsRequired();
        builder.Property(item => item.InternalAmount).HasColumnType("numeric(18,2)");
        builder.Property(item => item.ExternalAmount).HasColumnType("numeric(18,2)");
        builder.Property(item => item.MatchStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(item => item.Difference).HasColumnType("numeric(18,2)");
        builder.Property(item => item.RequiresSupportReview).IsRequired();
        builder.Property(item => item.Notes).HasColumnType("text");
        builder.HasIndex(item => item.ReconciliationRunId);
        builder.HasOne<ReconciliationRun>()
            .WithMany()
            .HasForeignKey(item => item.ReconciliationRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}