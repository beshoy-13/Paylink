using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Reconciliation;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class SettlementFileConfiguration : IEntityTypeConfiguration<SettlementFile>
{
    public void Configure(EntityTypeBuilder<SettlementFile> builder)
    {
        builder.ToTable("settlement_files");
        builder.HasKey(file => file.Id);

        builder.Property(file => file.BillerId).IsRequired();
        builder.Property(file => file.FileName).HasMaxLength(255).IsRequired();
        builder.Property(file => file.FileHash).HasMaxLength(64).IsRequired();
        builder.Property(file => file.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(file => file.ReceivedAt).IsRequired();
        builder.HasIndex(file => new { file.BillerId, file.FileHash }).IsUnique();
    }
}