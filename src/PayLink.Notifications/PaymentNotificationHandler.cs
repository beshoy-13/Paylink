using System.Globalization;

using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Notifications;

// Observer: subscribes to the payment events and turns each outcome into SMS + push (FR-22).
public sealed class PaymentNotificationHandler(INotificationDispatch dispatch) :
    IEventHandler<PaymentProcessing>,
    IEventHandler<PaymentCompleted>,
    IEventHandler<PaymentRefunded>,
    IEventHandler<PaymentFailed>
{
    private static readonly NotificationChannel[] SmsAndPush =
        [NotificationChannel.Sms, NotificationChannel.Push];

    public Task HandleAsync(PaymentProcessing domainEvent, CancellationToken cancellationToken = default) =>
        SendAsync(
            domainEvent.AccountId,
            domainEvent.PaymentId,
            NotificationTemplate.PaymentProcessing,
            $"Your payment of {Format(domainEvent.Amount)} (ref {domainEvent.Reference}) is being processed. " +
            "We will tell you when it is complete.",
            cancellationToken);

    public Task HandleAsync(PaymentCompleted domainEvent, CancellationToken cancellationToken = default) =>
        SendAsync(
            domainEvent.AccountId,
            domainEvent.PaymentId,
            NotificationTemplate.PaymentCompleted,
            $"Payment completed: {Format(domainEvent.Amount)} + fee {Format(domainEvent.Fee)} = " +
            $"{Format(domainEvent.Total)}. Ref {domainEvent.Reference}.",
            cancellationToken);

    public Task HandleAsync(PaymentRefunded domainEvent, CancellationToken cancellationToken = default) =>
        SendAsync(
            domainEvent.AccountId,
            domainEvent.PaymentId,
            NotificationTemplate.PaymentRefunded,
            $"Payment failed (ref {domainEvent.Reference}): {domainEvent.Reason}. " +
            $"{Format(domainEvent.RefundedAmount)} has been returned to your wallet.",
            cancellationToken);

    public Task HandleAsync(PaymentFailed domainEvent, CancellationToken cancellationToken = default) =>
        SendAsync(
            domainEvent.AccountId,
            domainEvent.PaymentId,
            NotificationTemplate.PaymentFailed,
            $"Payment failed (ref {domainEvent.Reference}): {domainEvent.Reason}. " +
            $"Your {Format(domainEvent.Amount)} charge was not completed. " +
            "The wallet hold release is not confirmed, so funds may still be held. " +
            "Check your available balance before trying again.",
            cancellationToken);

    private Task SendAsync(
        Guid accountId, Guid paymentId, NotificationTemplate template, string message,
        CancellationToken cancellationToken) =>
        dispatch.DispatchAsync(
            new NotificationRequest(accountId, paymentId, template, message, SmsAndPush),
            cancellationToken);

    private static string Format(Money money) =>
        money.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " EGP";
}