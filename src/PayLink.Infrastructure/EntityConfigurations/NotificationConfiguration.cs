using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using PayLink.Notifications;

namespace PayLink.Infrastructure.EntityConfigurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        builder.HasKey(notification => notification.Id);

        builder.Property(notification => notification.Channel)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(notification => notification.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(notification => notification.Template)
            .HasConversion<string>()
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(notification => notification.Recipient).IsRequired();
        builder.Property(notification => notification.Message).IsRequired();
        builder.Property(notification => notification.CreatedAt).IsRequired();
        builder.Property(notification => notification.AccountId).IsRequired();
        builder.Property(notification => notification.PaymentId);
        builder.Property(notification => notification.SentAt);
        builder.Property(notification => notification.NextAttemptAt);

        builder.HasIndex(notification => new
            {
                notification.PaymentId,
                notification.Template,
                notification.Channel
            })
            .IsUnique()
            .HasFilter("\"PaymentId\" IS NOT NULL")
            .HasDatabaseName("UX_notifications_PaymentId_Template_Channel");

        builder.OwnsMany(notification => notification.Attempts, attempts =>
        {
            attempts.ToTable("notification_attempts");
            attempts.WithOwner().HasForeignKey("NotificationId");
            attempts.Property<Guid>("NotificationId");
            attempts.Property(attempt => attempt.Number)
                .ValueGeneratedNever()
                .IsRequired();
            attempts.Property(attempt => attempt.AttemptedAt).IsRequired();
            attempts.Property(attempt => attempt.Error);
            attempts.HasKey("NotificationId", nameof(NotificationAttempt.Number));
        });
        builder.Navigation(notification => notification.Attempts)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
