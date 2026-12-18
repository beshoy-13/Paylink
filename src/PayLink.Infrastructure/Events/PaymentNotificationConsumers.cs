using MassTransit;

using PayLink.Notifications;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Events;

public sealed class PaymentProcessingConsumer(PaymentNotificationHandler handler) :
    IConsumer<PaymentProcessingIntegrationEvent>
{
    public Task Consume(ConsumeContext<PaymentProcessingIntegrationEvent> context) =>
        handler.HandleAsync(
            new PaymentProcessing(
                context.Message.PaymentId,
                context.Message.AccountId,
                context.Message.Reference,
                Money.Of(context.Message.Amount),
                context.Message.OccurredAt),
            context.CancellationToken);
}


public sealed class PaymentCompletedConsumer(PaymentNotificationHandler handler) :
    IConsumer<PaymentCompletedIntegrationEvent>
{
    public Task Consume(ConsumeContext<PaymentCompletedIntegrationEvent> context) =>
        handler.HandleAsync(
            new PaymentCompleted(
                context.Message.PaymentId,
                context.Message.AccountId,
                context.Message.Reference,
                Money.Of(context.Message.Amount),
                Money.Of(context.Message.Fee),
                Money.Of(context.Message.Total),
                context.Message.OccurredAt),
            context.CancellationToken);
}

public sealed class PaymentRefundedConsumer(PaymentNotificationHandler handler) :
    IConsumer<PaymentRefundedIntegrationEvent>
{
    public Task Consume(ConsumeContext<PaymentRefundedIntegrationEvent> context) =>
        handler.HandleAsync(
            new PaymentRefunded(
                context.Message.PaymentId,
                context.Message.AccountId,
                context.Message.Reference,
                Money.Of(context.Message.RefundedAmount),
                context.Message.Reason,
                context.Message.OccurredAt),
            context.CancellationToken);
}

public sealed class PaymentFailedConsumer(PaymentNotificationHandler handler) :
    IConsumer<PaymentFailedIntegrationEvent>
{
    public Task Consume(ConsumeContext<PaymentFailedIntegrationEvent> context) =>
        handler.HandleAsync(
            new PaymentFailed(
                context.Message.PaymentId,
                context.Message.AccountId,
                context.Message.Reference,
                Money.Of(context.Message.Amount),
                context.Message.Reason,
                context.Message.OccurredAt),
            context.CancellationToken);
}