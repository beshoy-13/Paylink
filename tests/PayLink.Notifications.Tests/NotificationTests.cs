namespace PayLink.Notifications.Tests;

public class NotificationTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    [Fact]
    public void Create_IsPendingAndDueImmediately()
    {
        var notification = CreateNotification();

        Assert.Equal(NotificationStatus.Pending, notification.Status);
        Assert.Equal(0, notification.RetryCount);
        Assert.True(notification.IsDue(Start));
    }

    [Fact]
    public void RecordDelivered_MarksDeliveredAndStoresSentAt()
    {
        var notification = CreateNotification();

        notification.RecordDelivered(Start);

        Assert.Equal(NotificationStatus.Delivered, notification.Status);
        Assert.Equal(Start, notification.SentAt);
        Assert.Null(notification.NextAttemptAt);
        Assert.Null(Assert.Single(notification.Attempts).Error);
    }

    [Fact]
    public void RecordFailedAttempt_SchedulesRetryAfterInterval()
    {
        var notification = CreateNotification();

        notification.RecordFailedAttempt(Start, "timeout", maxRetries: 3, Interval);

        Assert.Equal(NotificationStatus.Pending, notification.Status);
        Assert.Equal(Start + Interval, notification.NextAttemptAt);
        Assert.False(notification.IsDue(Start));
        Assert.True(notification.IsDue(Start + Interval));
    }

    // US-29 "Exhaustion": first attempt and all 3 retries fail (4 attempts) -> Undelivered.
    [Fact]
    public void RecordFailedAttempt_FourFailures_BecomesUndelivered()
    {
        var notification = CreateNotification();

        for (var i = 0; i < 3; i++)
        {
            notification.RecordFailedAttempt(Start.AddMinutes(i), "timeout", 3, Interval);
            Assert.Equal(NotificationStatus.Pending, notification.Status);
        }

        notification.RecordFailedAttempt(Start.AddMinutes(3), "timeout", 3, Interval);

        Assert.Equal(NotificationStatus.Undelivered, notification.Status);
        Assert.Equal(4, notification.Attempts.Count);
        Assert.Equal(3, notification.RetryCount);
        Assert.Null(notification.NextAttemptAt);
    }

    // US-29 "Record": each attempt stores number, time and error.
    [Fact]
    public void Attempts_StoreNumberTimeAndError()
    {
        var notification = CreateNotification();

        notification.RecordFailedAttempt(Start, "gateway timeout", 3, Interval);
        notification.RecordDelivered(Start + Interval);

        Assert.Equal(new NotificationAttempt(1, Start, "gateway timeout"), notification.Attempts[0]);
        Assert.Equal(new NotificationAttempt(2, Start + Interval, null), notification.Attempts[1]);
    }

    [Fact]
    public void RecordAttempt_AfterFinalStatus_Throws()
    {
        var notification = CreateNotification();
        notification.RecordDelivered(Start);

        Assert.Throws<InvalidOperationException>(() => notification.RecordDelivered(Start));
        Assert.Throws<InvalidOperationException>(
            () => notification.RecordFailedAttempt(Start, "x", 3, Interval));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Create_WithoutRecipient_Throws(string recipient)
    {
        Assert.Throws<ArgumentException>(() => Notification.Create(
            Guid.NewGuid(), Guid.NewGuid(), NotificationChannel.Sms, recipient,
            NotificationTemplate.PaymentCompleted, "hello", Start));
    }

    private static Notification CreateNotification() => Notification.Create(
        Guid.NewGuid(), Guid.NewGuid(), NotificationChannel.Sms, "+201000000000",
        NotificationTemplate.PaymentCompleted, "Payment completed", Start);
}