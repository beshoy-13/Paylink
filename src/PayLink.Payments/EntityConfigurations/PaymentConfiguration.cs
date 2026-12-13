using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.SharedKernel;

namespace PayLink.Payments.EntityConfigurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.AccountId).IsRequired();
        builder.Property(p => p.AgentAccountId);
        builder.Property(p => p.BillerServiceId).IsRequired();
        builder.Property(p => p.BillerReference).HasMaxLength(128);
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.CompletedAt);

        ConfigureMoney(builder.Property(p => p.Amount));
        ConfigureMoney(builder.Property(p => p.FeeAmount));
        ConfigureMoney(builder.Property(p => p.TotalAmount));

        // Status is derived from the state object, so it has no own column
        // mapping. The state field keeps the single persisted status value.
        builder.Ignore(p => p.Status);

        builder.Property<PaymentState>("_state")
            .HasColumnName("status")
            .HasConversion(
                state => state.Status,
                status => PaymentState.FromStatus(status))
            .IsRequired();

        builder.HasIndex(p => p.AccountId);
        builder.HasIndex(p => p.BillerServiceId);
    }

    private static void ConfigureMoney(PropertyBuilder<Money> property) =>
        property
            .HasConversion(money => money.Amount, value => Money.Of(value))
            .HasColumnType("numeric(18,2)");
}