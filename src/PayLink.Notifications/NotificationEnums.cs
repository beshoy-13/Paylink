namespace PayLink.Notifications;

// Email is listed in the class diagram; FR-22 only requires SMS and push.
public enum NotificationChannel
{
    Sms,
    Push,
    Email
}

// Pending: waiting for its first attempt or a retry. Delivered and Undelivered are final.
public enum NotificationStatus
{
    Pending,
    Delivered,
    Undelivered
}

public enum NotificationTemplate
{
    PaymentProcessing,
    PaymentCompleted,
    PaymentFailed,
    PaymentRefunded,
}