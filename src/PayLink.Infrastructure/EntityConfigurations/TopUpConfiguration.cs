using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Accounts;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class TopUpConfiguration : IEntityTypeConfiguration<TopUp>
{
    public void Configure(EntityTypeBuilder<TopUp> builder)
    {
        builder.ToTable("topups", t =>
            t.HasCheckConstraint("CK_topups_amount_positive", "\"Amount\" > 0"));
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Amount).HasColumnType("numeric(18,2)").IsRequired();

        builder.Property(t => t.Method).HasConversion<string>().HasMaxLength(32);

        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(32);

        builder.Property(t => t.ExternalReference).HasMaxLength(255);

        builder.Property(t => t.CreatedAt).IsRequired();

        builder.HasOne<Wallet>().WithMany().HasForeignKey(t => t.WalletId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.InitiatedByAccountId).OnDelete(DeleteBehavior.Restrict);
    }
}