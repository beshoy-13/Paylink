using PayLink.SharedKernel;

namespace PayLink.Accounts;

public sealed record TopUpOutcome(Guid TopUpId, Money Amount, Money NewAvailable, bool IsReplay);

public interface ITopUpService
{
    Task<Result<TopUpOutcome>> TopUpByCardAsync(
        Guid accountId, Money amount, string cardToken, string idempotencyKey, CancellationToken ct = default);

    Task<Result<TopUpOutcome>> TopUpByAgentCashAsync(
        Guid accountId, Guid agentId, Money amount, string idempotencyKey, CancellationToken ct = default);
}