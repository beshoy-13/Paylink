using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Payments.EntityConfigurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.AccountId)
               .IsRequired();

        builder.Property(p => p.AgentAccountId);

        // PostgreSQL xmin is a hidden system column that changes on every
        // update. Mapping a uint property to it gives optimistic concurrency
        // without adding a real column or a migration.
        builder.Property(p => p.Version)
               .HasColumnName("xmin")
               .HasColumnType("xid")
               .IsRowVersion();

        builder.Property(p => p.BillerServiceId)
               .IsRequired();

        builder.Property(p => p.Amount)
               .HasColumnType("numeric(18,2)")
               .IsRequired();

        builder.Property(p => p.FeeAmount)
               .HasColumnType("numeric(18,2)")
               .IsRequired();

        builder.Property(p => p.TotalAmount)
               .HasColumnType("numeric(18,2)")
               .IsRequired();

        builder.Property(p => p.BillerReference)
               .HasMaxLength(255);

        builder.Property(p => p.FailureReason)
               .HasMaxLength(500);

        builder.Property(p => p.CreatedAt)
               .IsRequired();

        builder.Property(p => p.CompletedAt);

        builder.Property(p => p.UnknownAt);
        builder.Property(p => p.RecoveryAttempts)
               .HasDefaultValue(0)
               .IsRequired();
        builder.Property(p => p.ReleaseAttempts)
               .HasDefaultValue(0)
               .IsRequired();
        builder.Property(p => p.NextRecoveryAt);
        builder.Property(p => p.RecoveryClaimToken)
               .IsConcurrencyToken();
        builder.Property(p => p.RecoveryClaimedBy)
               .HasMaxLength(200);
        builder.Property(p => p.RecoveryLeaseExpiresAt);

        // Status is derived from the state object, so it is not a separate
        // mapped property. The state itself is persisted in the Status column.
        builder.Ignore(p => p.Status);

        builder.Property<PaymentState>("_state")
               .HasColumnName("Status")
               .HasConversion(
                   state => state.Status.ToString(),
                   value => StateFromDatabase(value))
               .HasMaxLength(32)
               .IsRequired();

        builder.HasIndex(p => p.AccountId);
        builder.HasIndex(p => p.BillerServiceId);
        builder.HasIndex(p => p.NextRecoveryAt);
    }

    private static PaymentState StateFromDatabase(string value) => value switch
    {
        nameof(PaymentStatus.Initiated) => InitiatedPaymentState.Instance,
        nameof(PaymentStatus.FundsHeld) => FundsHeldPaymentState.Instance,
        nameof(PaymentStatus.SentToBiller) => SentToBillerPaymentState.Instance,
        nameof(PaymentStatus.Completed) => CompletedPaymentState.Instance,
        nameof(PaymentStatus.Rejected) => RejectedPaymentState.Instance,
        nameof(PaymentStatus.Failed) => FailedPaymentState.Instance,
        nameof(PaymentStatus.Unknown) => UnknownPaymentState.Instance,
        nameof(PaymentStatus.Refunded) => RefundedPaymentState.Instance,
        _ => throw new ArgumentOutOfRangeException(
            nameof(value), value, "Unknown payment status.")
    };
}