namespace PayLink.Fraud;
public enum FraudRuleType
{
    SingleTransactionLimit,
    DailyLimit,
    VelocityCheck,
    AccountStatus
}

public sealed class FraudRule
{
    private FraudRule() { } 

    public FraudRule(string name, FraudRuleType ruleType, string configuration, bool isActive = true)
    {
        Id = Guid.NewGuid();
        Name = name;
        RuleType = ruleType;
        Configuration = configuration;
        IsActive = isActive;
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public FraudRuleType RuleType { get; private set; }
    public string Configuration { get; private set; } = "{}"; // JSONB in PostgreSQL
    public bool IsActive { get; private set; }

    public void UpdateConfiguration(string configuration) => Configuration = configuration;
    public void Activate() => IsActive = true;
    public void Deactivate() => IsActive = false;
}