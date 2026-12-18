// PayLink.Fraud/FraudStatus.cs
namespace PayLink.Fraud;

public sealed record FraudStatus(
    Guid AccountId,
    bool AccountBlocked,
    bool VelocityBlocked,
    DateTimeOffset? VelocityBlockedUntil,
    decimal DailyLimit,
    decimal SpentToday,
    decimal RemainingToday);