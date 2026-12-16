using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Payments.EntityConfigurations;

internal sealed class PaymentIdempotencyConfiguration
    : IEntityTypeConfiguration<PaymentIdempotency>
{
    public void Configure(EntityTypeBuilder<PaymentIdempotency> builder)
    {
        builder.ToTable("payment_idempotency");

        // The composite primary key is the unique, account-scoped claim on a
        // key. PostgreSQL enforces it for all concurrent processes.
        builder.HasKey(x => new { x.AccountId, x.Key });

        builder.Property(x => x.AccountId)
               .IsRequired();

        builder.Property(x => x.Key)
               .HasMaxLength(255)
               .IsRequired();

        builder.Property(x => x.RequestFingerprint)
               .HasMaxLength(64)
               .IsFixedLength()
               .IsRequired();

        builder.Property(x => x.PaymentId)
               .IsRequired();

        builder.Property(x => x.CreatedAt)
               .IsRequired();

        builder.Property(x => x.Status)
               .HasConversion<string>()
               .HasMaxLength(20)
               .IsRequired();

        builder.HasOne(x => x.Payment)
               .WithMany()
               .HasForeignKey(x => x.PaymentId)
               .OnDelete(DeleteBehavior.Restrict)
               .IsRequired();

        // One payment can be claimed by at most one idempotency entry.
        builder.HasIndex(x => x.PaymentId).IsUnique();
    }
}