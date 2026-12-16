using MassTransit;

using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Events;

public sealed class MassTransitEventPublisher(IPublishEndpoint publishEndpoint) : IEventPublisher
{
    public Task PublishAsync<TEvent>(
        TEvent domainEvent,
        CancellationToken cancellationToken = default)
        where TEvent : class =>
        publishEndpoint.Publish(domainEvent, cancellationToken);
}
