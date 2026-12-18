using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Reconciliation;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.ToTable("reconciliation_runs");
        builder.HasKey(run => run.Id);

        builder.Property(run => run.BillerId).IsRequired();
        builder.Property(run => run.SettlementFileId).IsRequired();
        builder.Property(run => run.StartedAt).IsRequired();
        builder.Property(run => run.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(run => run.ReportReference).HasMaxLength(64);
        builder.HasIndex(run => run.SettlementFileId).IsUnique();
        builder.HasOne<SettlementFile>()
            .WithMany()
            .HasForeignKey(run => run.SettlementFileId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}