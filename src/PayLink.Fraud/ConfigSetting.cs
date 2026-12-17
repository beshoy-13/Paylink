namespace PayLink.Fraud;
public sealed class ConfigSetting
{
    private ConfigSetting() { } // EF Core

    public ConfigSetting(Guid id, string key, string value, Guid? updatedByAccountId, DateTimeOffset updatedAt)
    {
        Id = id;
        Key = key;
        Value = value;
        UpdatedByAccountId = updatedByAccountId;
        UpdatedAt = updatedAt;
    }

    public Guid Id { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Value { get; private set; } = "{}"; // JSONB in PostgreSQL
    public Guid? UpdatedByAccountId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Update(string value, Guid? updatedByAccountId, DateTimeOffset updatedAt)
    {
        Value = value;
        UpdatedByAccountId = updatedByAccountId;
        UpdatedAt = updatedAt;
    }
}