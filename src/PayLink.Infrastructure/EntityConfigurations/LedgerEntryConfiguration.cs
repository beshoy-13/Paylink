using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Accounts.EntityConfigurations;

internal class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {

        builder.ToTable("ledger_entries", t =>
              t.HasCheckConstraint("CK_ledger_entries_amount_positive", "\"Amount\" > 0"));

        builder.HasKey(l => l.Id);

        builder.Property(l => l.WalletId)
               .IsRequired();


        builder.HasOne<Wallet>()
              .WithMany()
              .HasForeignKey(l => l.WalletId)
              .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => new { l.PaymentId, l.EntryType }).IsUnique();

        builder.HasIndex(l => new { l.TopUpId, l.EntryType }).IsUnique();

        builder.HasOne<TopUp>().WithMany()
                  .HasForeignKey(e => e.TopUpId)
                  .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => l.PaymentId);

        builder.HasIndex(l => l.RefundRequestId);

        builder.Property(l => l.Amount)
                .HasColumnType("numeric(18,2)")
                .IsRequired();

        builder.Property(l => l.EntryType)
               .HasConversion<string>()
               .HasMaxLength(32);

        builder.Property(l => l.Description)
              .HasColumnType("text");

        builder.Property(l => l.CreatedAt)
               .IsRequired();

    }
}