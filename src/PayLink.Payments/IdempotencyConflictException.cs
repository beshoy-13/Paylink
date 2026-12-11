namespace PayLink.Payments;

public sealed class IdempotencyConflictException : InvalidOperationException
{
    public IdempotencyConflictException(Guid accountId, string key)
        : base($"Idempotency key '{key}' has already been used with a different request for account '{accountId}'.")
    {
        AccountId = accountId;
        Key = key;
    }

    public Guid AccountId { get; }
    public string Key { get; }
}