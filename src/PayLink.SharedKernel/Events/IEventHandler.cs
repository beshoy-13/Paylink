namespace PayLink.SharedKernel.Events;

// Observer: a module subscribes to an in-process event by implementing this interface.
// Handlers run after the publisher has saved its change, so a failing handler
// must never undo that change (for example, a lost SMS never changes a payment).
public interface IEventHandler<in TEvent>
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken = default);
}