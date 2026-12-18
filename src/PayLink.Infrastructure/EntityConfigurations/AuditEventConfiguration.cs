using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Accounts;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.EntityConfigurations;

public sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable("audit_events");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.EventType)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(e => e.EntityType)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(e => e.EntityId)
            .IsRequired();

        builder.Property(e => e.Details)
            .HasColumnType("jsonb")
            .HasConversion(
                v => ToJsonOrNull(v),   
                v => v);                

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(e => e.ActorAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        // Fast lookup: "all events for a specific entity (e.g. Wallet/Hold/Payment)"
        builder.HasIndex(e => new { e.EntityType, e.EntityId });

        // Fast lookup: "all events triggered by an actor, ordered by time"
        builder.HasIndex(e => new { e.ActorAccountId, e.CreatedAt });

        // Fast lookup: recent events by type
        builder.HasIndex(e => new { e.EventType, e.CreatedAt });
    }

    private static string? ToJsonOrNull(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
            return null;                       // "" is not valid JSON; null is fine

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(details);
            return details;                    // already valid JSON, keep it
        }
        catch (System.Text.Json.JsonException)
        {
            // plain text: wrap it so it becomes valid JSON
            return System.Text.Json.JsonSerializer.Serialize(new { message = details });
        }
    }
}