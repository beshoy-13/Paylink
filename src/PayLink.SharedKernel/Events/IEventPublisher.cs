namespace PayLink.SharedKernel.Events;

public interface IEventPublisher
{
        Task PublishAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : class;
}