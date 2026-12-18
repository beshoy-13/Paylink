using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using PayLink.Infrastructure.Events;
using PayLink.Notifications;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Tests;

public sealed class PaymentEventMessagingTests
{
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid PaymentId = Guid.NewGuid();

    [Fact]
    public async Task MassTransitPublisherPublishesPaymentIntegrationContracts()
    {
        var services = new ServiceCollection();
        services.AddMassTransitTestHarness();

        await using var provider = services.BuildServiceProvider(true);
        var harness = provider.GetTestHarness();
        await harness.Start();
        using var scope = provider.CreateScope();

        var publisher = new MassTransitEventPublisher(
            scope.ServiceProvider.GetRequiredService<IPublishEndpoint>());

        await publisher.PublishAsync(ProcessingEvent());
        await publisher.PublishAsync(CompletedEvent());
        await publisher.PublishAsync(RefundedEvent());
        await publisher.PublishAsync(FailedEvent());

        Assert.True(await harness.Published.Any<PaymentProcessingIntegrationEvent>());
        Assert.True(await harness.Published.Any<PaymentCompletedIntegrationEvent>());
        Assert.True(await harness.Published.Any<PaymentRefundedIntegrationEvent>());
        Assert.True(await harness.Published.Any<PaymentFailedIntegrationEvent>());
    }

    [Fact]
    public async Task ConsumersDispatchEachOutcomeAndIgnoreDuplicateNotifications()
    {
        var repository = new InMemoryNotificationRepository();
        var sms = new SimulatedNotificationSender(NotificationChannel.Sms);
        var push = new SimulatedNotificationSender(NotificationChannel.Push);
        var dispatch = new NotificationService(
            repository,
            new TestRecipientDirectory(
                AccountId,
                new RecipientContact("+201000000000", "push-token")),
            [sms, push],
            TimeProvider.System,
            new NotificationOptions());

        var services = CreateHarnessServices(dispatch);
        await using var provider = services.BuildServiceProvider(true);
        var harness = provider.GetTestHarness();
        await harness.Start();

        await harness.Bus.Publish(ProcessingEvent());
        await harness.Bus.Publish(CompletedEvent());
        await harness.Bus.Publish(RefundedEvent());
        await harness.Bus.Publish(CompletedEvent());
        Assert.True(await harness.Consumed.Any<PaymentProcessingIntegrationEvent>());
        Assert.True(await harness.Consumed.Any<PaymentCompletedIntegrationEvent>());
        Assert.True(await harness.Consumed.Any<PaymentRefundedIntegrationEvent>());

        var notifications = await repository.GetByPaymentAsync(PaymentId);
        Assert.Equal(6, notifications.Count);
        Assert.Equal(
            [
                NotificationTemplate.PaymentProcessing,
                NotificationTemplate.PaymentCompleted,
                NotificationTemplate.PaymentRefunded,
            ],
            notifications.Select(notification => notification.Template).Distinct().Order().ToArray());
        Assert.Equal(3, sms.Sent.Count);
        Assert.Equal(3, push.Sent.Count);
    }

    [Fact]
    public async Task ConsumerFailureIsRetriedAndReportedToMassTransit()
    {
        var dispatch = new FailingNotificationDispatch();
        var services = CreateHarnessServices(dispatch);
        await using var provider = services.BuildServiceProvider(true);
        var harness = provider.GetTestHarness();
        await harness.Start();

        await harness.Bus.Publish(ProcessingEvent());
        Assert.True(await harness.Consumed.Any<PaymentProcessingIntegrationEvent>());
        await harness.InactivityTask;

        Assert.Equal(3, dispatch.Calls);
        Assert.True(
            await harness.Published.Any<Fault<PaymentProcessingIntegrationEvent>>());
    }

    [Fact]
    public async Task ConsumerDispatchesFailureWhenHoldReleaseIsPending()
    {
        var repository = new InMemoryNotificationRepository();
        var sms = new SimulatedNotificationSender(NotificationChannel.Sms);
        var push = new SimulatedNotificationSender(NotificationChannel.Push);
        var dispatch = new NotificationService(
            repository,
            new TestRecipientDirectory(
                AccountId,
                new RecipientContact("+201000000000", "push-token")),
            [sms, push],
            TimeProvider.System,
            new NotificationOptions());

        var services = CreateHarnessServices(dispatch);
        await using var provider = services.BuildServiceProvider(true);
        var harness = provider.GetTestHarness();
        await harness.Start();

        await harness.Bus.Publish(FailedEvent());

        Assert.True(await harness.Consumed.Any<PaymentFailedIntegrationEvent>());
        var notifications = await repository.GetByPaymentAsync(PaymentId);
        Assert.Equal(2, notifications.Count);
        Assert.All(notifications, notification =>
        {
            Assert.Equal(NotificationTemplate.PaymentFailed, notification.Template);
            Assert.Contains("biller refused", notification.Message);
            Assert.Contains("hold release is not confirmed", notification.Message);
            Assert.Contains("funds may still be held", notification.Message);
        });
        Assert.Single(sms.Sent);
        Assert.Single(push.Sent);
    }

    private static ServiceCollection CreateHarnessServices(INotificationDispatch dispatch)
    {
        var services = new ServiceCollection();
        services.AddSingleton(dispatch);
        services.AddScoped<PaymentNotificationHandler>();
        services.AddMassTransitTestHarness(bus =>
        {
            bus.AddConsumer<PaymentProcessingConsumer>();
            bus.AddConsumer<PaymentCompletedConsumer>();
            bus.AddConsumer<PaymentRefundedConsumer>();
            bus.AddConsumer<PaymentFailedConsumer>();
            bus.AddConfigureEndpointsCallback((_, _, endpoint) =>
                endpoint.UseMessageRetry(retry => retry.Immediate(2)));
            bus.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
        });
        return services;
    }

    private static PaymentProcessingIntegrationEvent ProcessingEvent() =>
        new(PaymentId, AccountId, "PL-1001", 350m, DateTimeOffset.UtcNow);

    private static PaymentCompletedIntegrationEvent CompletedEvent() =>
        new(PaymentId, AccountId, "PL-1001", 350m, 2.5m, 352.5m, DateTimeOffset.UtcNow);

    private static PaymentRefundedIntegrationEvent RefundedEvent() =>
        new(PaymentId, AccountId, "PL-1001", 352.5m, "biller refused", DateTimeOffset.UtcNow);

    private static PaymentFailedIntegrationEvent FailedEvent() =>
        new(PaymentId, AccountId, "PL-1001", 352.5m, "biller refused", DateTimeOffset.UtcNow);

    private sealed class TestRecipientDirectory(Guid accountId, RecipientContact contact) : IRecipientDirectory
    {
        public Task<RecipientContact?> FindAsync(
            Guid requestedAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(requestedAccountId == accountId ? contact : null);
    }

    private sealed class FailingNotificationDispatch : INotificationDispatch
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<IReadOnlyList<Notification>> DispatchAsync(
            NotificationRequest request,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            throw new InvalidOperationException("Notification storage is unavailable.");
        }

        public Task<int> RetryDueAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }
}