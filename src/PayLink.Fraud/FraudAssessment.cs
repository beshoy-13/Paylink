namespace PayLink.Fraud;
public enum FraudAssessmentResult
{
    Pass,
    Flag,
    Block
}

public sealed class FraudAssessment
{
    private FraudAssessment() { }

    public FraudAssessment(
        Guid accountId,
        Guid fraudRuleId,
        Guid? paymentId,
        FraudAssessmentResult result,
        string reason,
        DateTimeOffset assessedAt)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
        FraudRuleId = fraudRuleId;
        PaymentId = paymentId;
        Result = result;
        Reason = reason;
        AssessedAt = assessedAt;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid FraudRuleId { get; private set; }
    public Guid? PaymentId { get; private set; }
    public FraudAssessmentResult Result { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset AssessedAt { get; private set; }
}