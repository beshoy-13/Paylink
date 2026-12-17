using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Accounts;

namespace PayLink.Infrastructure.EntityConfigurations;

internal class HoldConfiguration : IEntityTypeConfiguration<Hold>
{
    public void Configure(EntityTypeBuilder<Hold> builder)
    {
        builder.ToTable("holds", t =>
            t.HasCheckConstraint("CK_holds_amount_positive", "\"Amount\" > 0"));
        builder.HasKey(h => h.Id);

        builder.HasOne<Wallet>()
               .WithMany()
               .HasForeignKey(h => h.WalletId)
               .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => h.WalletId);

        // paymentId is not a foreign key for now
        builder.HasIndex(h => h.PaymentId).IsUnique();

        builder.HasIndex(h => h.WalletId);
        builder.Property(h => h.Amount).HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(h => h.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsConcurrencyToken();
        builder.Property(h => h.CreatedAt).IsRequired();


    }
}