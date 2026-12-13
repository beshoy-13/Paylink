using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Payments.EntityConfigurations;

internal sealed class PaymentIdempotencyConfiguration
    : IEntityTypeConfiguration<PaymentIdempotency>
{
    public void Configure(EntityTypeBuilder<PaymentIdempotency> builder)
    {
        builder.ToTable("payment_idempotency");

        // Account-scoped uniqueness: one key per account, across all processes.
        builder.HasKey(x => new { x.AccountId, x.Key });

        builder.Property(x => x.Key).HasMaxLength(255).IsRequired();
        builder.Property(x => x.RequestFingerprint)
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.UpdatedAt).IsRequired();

        builder.HasOne(x => x.Payment)
            .WithMany()
            .HasForeignKey(x => x.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);

        // One payment can be claimed by one idempotency key only.
        builder.HasIndex(x => x.PaymentId).IsUnique();

        // Stale in-progress claims are looked up by age.
        builder.HasIndex(x => new { x.Status, x.UpdatedAt });
    }
}