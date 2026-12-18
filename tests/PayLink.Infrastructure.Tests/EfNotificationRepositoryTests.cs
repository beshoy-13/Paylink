using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;
using PayLink.Notifications;

namespace PayLink.Infrastructure.Tests;

[Collection("Postgres")]
public sealed class EfNotificationRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task NotificationsAndAttemptsSurviveRepositoryRecreation_AndDuplicateOutcomeIsIgnored()
    {
        var accountId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var notification = Notification.Create(
            accountId,
            paymentId,
            NotificationChannel.Sms,
            "+201000000000",
            NotificationTemplate.PaymentCompleted,
            "Payment completed",
            now);

        await using (var db = fixture.CreateDbContext())
        {
            var repository = new EfNotificationRepository(db);
            Assert.True(await repository.TryAddAsync(notification));
            notification.RecordFailedAttempt(now, "gateway timeout", maxRetries: 3, TimeSpan.FromMinutes(1));
            await repository.UpdateAsync(notification);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var repository = new EfNotificationRepository(db);
            var restored = Assert.Single(await repository.GetByPaymentAsync(paymentId));

            Assert.Equal(NotificationStatus.Pending, restored.Status);
            AssertTimestampWithinPostgresPrecision(now.AddMinutes(1), restored.NextAttemptAt);
            var attempt = Assert.Single(restored.Attempts);
            Assert.Equal(1, attempt.Number);
            AssertTimestampWithinPostgresPrecision(now, attempt.AttemptedAt);
            Assert.Equal("gateway timeout", attempt.Error);

            var duplicate = Notification.Create(
                accountId,
                paymentId,
                NotificationChannel.Sms,
                "+201000000000",
                NotificationTemplate.PaymentCompleted,
                "Payment completed",
                now);
            Assert.False(await repository.TryAddAsync(duplicate));
        }
    }

    private static void AssertTimestampWithinPostgresPrecision(
        DateTimeOffset expected,
        DateTimeOffset? actual)
    {
        Assert.NotNull(actual);
        Assert.InRange(
            (actual.Value - expected).Duration(),
            TimeSpan.Zero,
            TimeSpan.FromTicks(TimeSpan.TicksPerMicrosecond));
    }

    public sealed class NotificationPersistenceModelTests
    {
        [Fact]
        public void NotificationModelHasUniqueOutcomeKeyAndOwnedAttemptHistory()
        {
            var options = new DbContextOptionsBuilder<PayLinkDbContext>()
                .UseNpgsql("Host=localhost;Database=paylink;Username=paylink;Password=unused")
                .Options;

            using var db = new PayLinkDbContext(options);
            var notification = db.Model.FindEntityType(typeof(Notification));
            Assert.NotNull(notification);
            Assert.Contains(
                notification.GetIndexes(),
                index => index.IsUnique &&
                         index.GetDatabaseName() == "UX_notifications_PaymentId_Template_Channel");
            var attempts = notification.FindNavigation(nameof(Notification.Attempts));
            Assert.NotNull(attempts);
            Assert.Equal(
                ValueGenerated.Never,
                attempts!.TargetEntityType.FindProperty(nameof(NotificationAttempt.Number))!.ValueGenerated);
        }
    }

    [Fact]
    public async Task RetryExhaustionPersistsUndeliveredStatusAndAttemptHistory()
    {
        var paymentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var notification = Notification.Create(
            Guid.NewGuid(),
            paymentId,
            NotificationChannel.Push,
            "device-token",
            NotificationTemplate.PaymentFailed,
            "Payment failed",
            now);

        await using (var db = fixture.CreateDbContext())
        {
            var repository = new EfNotificationRepository(db);
            Assert.True(await repository.TryAddAsync(notification));
            for (var attempt = 0; attempt < 4; attempt++)
            {
                notification.RecordFailedAttempt(
                    now.AddMinutes(attempt),
                    "provider unavailable",
                    maxRetries: 3,
                    TimeSpan.FromMinutes(1));
            }

            await repository.UpdateAsync(notification);
        }

        await using var reloadedDb = fixture.CreateDbContext();
        var reloaded = Assert.Single(
            await new EfNotificationRepository(reloadedDb).GetByPaymentAsync(paymentId));
        Assert.Equal(NotificationStatus.Undelivered, reloaded.Status);
        Assert.Equal(4, reloaded.Attempts.Count);
        Assert.Equal(3, reloaded.RetryCount);
        Assert.Null(reloaded.NextAttemptAt);
    }
}