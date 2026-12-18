using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.BillerIntegration;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class BillerCallbackEventConfiguration : IEntityTypeConfiguration<BillerCallbackEvent>
{
    public void Configure(EntityTypeBuilder<BillerCallbackEvent> builder)
    {
        builder.ToTable("biller_callback_events");
        builder.HasKey(e => e.Id);

        builder.Property(e => e.ExternalEventId).HasMaxLength(255).IsRequired();
        builder.Property(e => e.PaymentReference).HasMaxLength(255).IsRequired();
        builder.Property(e => e.ReceivedAt).IsRequired();

        builder.HasIndex(e => new { e.BillerIntegrationId, e.ExternalEventId }).IsUnique();
    }
}