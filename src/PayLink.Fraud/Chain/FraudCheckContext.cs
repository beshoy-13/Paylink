using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class FraudCheckContext(FraudAssessmentRequest request, DateTimeOffset now)
{
    public FraudAssessmentRequest Request { get; } = request;
    public DateTimeOffset Now { get; } = now;
    public FraudAccountSnapshot? Account { get; set; }
}