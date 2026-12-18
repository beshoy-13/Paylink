namespace PayLink.SharedKernel.Auditing;

public sealed class AuditEvent
{
    private AuditEvent() { }

    public AuditEvent(
        Guid id,
        Guid? actorAccountId,
        string eventType,
        string entityType,
        Guid entityId,
        string? details,
        DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("EventType is required.", nameof(eventType));
        if (string.IsNullOrWhiteSpace(entityType))
            throw new ArgumentException("EntityType is required.", nameof(entityType));

        Id = id;
        ActorAccountId = actorAccountId;
        EventType = eventType;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string? Details { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}