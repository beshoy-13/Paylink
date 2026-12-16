using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using PayLink.SharedKernel.Events;

namespace PayLink.Infrastructure.Events;

public sealed class InProcessEventPublisher(
    IServiceProvider services,
    ILogger<InProcessEventPublisher> logger) : IEventPublisher
{
    public async Task PublishAsync<TEvent>(
        TEvent domainEvent,
        CancellationToken cancellationToken = default)
    {
        var handlers = services.GetServices<IEventHandler<TEvent>>().ToArray();
        if (handlers.Length == 0)
        {
            logger.LogWarning(
                "No handlers are registered for payment event {EventType}.",
                typeof(TEvent).Name);
            return;
        }

        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(domainEvent, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Event handler {HandlerType} failed for {EventType}.",
                    handler.GetType().Name,
                    typeof(TEvent).Name);
            }
        }
    }
}
