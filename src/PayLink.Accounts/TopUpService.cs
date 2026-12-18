using System.Security.Cryptography;
using System.Text;

using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal sealed class TopUpService(
    IWalletRepository repository,
    IAccountRepository accounts,
    IWalletOperations wallet) : ITopUpService
{
    public Task<Result<TopUpOutcome>> TopUpByCardAsync(
        Guid accountId, Money amount, string cardToken, string idempotencyKey, CancellationToken ct = default) =>
        RunAsync(accountId, amount, TopUpMethod.Card, agentId: null, cardToken, idempotencyKey);   

    public async Task<Result<TopUpOutcome>> TopUpByAgentCashAsync(
        Guid accountId, Guid agentId, Money amount, string idempotencyKey, CancellationToken ct = default)
    {
        // An agent must not mint money for themselves.
        if (agentId == accountId)
            return Result.Fail<TopUpOutcome>("topup.self_not_allowed",
                "An agent cannot top up their own account.");

        // The caller must be a real, active Agent account.
        var agent = await accounts.FindAsync(agentId, ct);
        if (agent is null || agent.Role != AccountRole.Agent)
            return Result.Fail<TopUpOutcome>("agent.invalid", "The caller is not a valid agent.");
        if (agent.Status == AccountStatus.Blocked)
            return Result.Fail<TopUpOutcome>("account.blocked", "The agent account is blocked.");

        return await RunAsync(accountId, amount, TopUpMethod.AgentCash, agentId, reference: null, idempotencyKey);
    }

    private async Task<Result<TopUpOutcome>> RunAsync(
        Guid accountId, Money amount, TopUpMethod method,
        Guid? agentId, string? reference, string idempotencyKey)
    {
        Guid? walletId = await repository.GetWalletIdByAccountIdAsync(accountId);
        if (walletId is null)
            return Result.Fail<TopUpOutcome>("account.not_found", "The account was not found.");

        Guid topUpId = DeriveId(accountId, idempotencyKey);

        // A completed top-up with this id already exists, so this request is a replay.
        var existing = await repository.GetTopUpAsync(topUpId);
        bool isReplay = existing is not null && existing.Status == TopUpStatus.Completed;

        WalletResult result = await wallet.TopUpAsync(
            topUpId, walletId.Value, amount, method, agentId, reference);

        if (!result.Succeeded)                                        
            return Map(result.Failure);                                

        var balances = await wallet.GetBalancesAsync(walletId.Value);
        return Result.Ok(new TopUpOutcome(
            topUpId, amount, balances!.AvailableBalance, isReplay));
    }

    // Same account + same key => same id. Different account => different id.
    private static Guid DeriveId(Guid accountId, string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{accountId:N}:{key.Trim()}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static Result<TopUpOutcome> Map(WalletFailure failure) => failure switch
    {
        WalletFailure.InvalidAmount => Result.Fail<TopUpOutcome>("request.invalid_amount", "Amount must be greater than zero."),
        WalletFailure.WalletNotFound => Result.Fail<TopUpOutcome>("account.not_found", "The account was not found."),
        WalletFailure.AccountBlocked => Result.Fail<TopUpOutcome>("account.blocked", "The account is blocked."),
        WalletFailure.NotAnAgent => Result.Fail<TopUpOutcome>("agent.invalid", "The agent is not valid for this top-up."),
        WalletFailure.CardDeclined => Result.Fail<TopUpOutcome>("card.declined", "The card was declined."),
        WalletFailure.InsufficientFunds => Result.Fail<TopUpOutcome>("agent.insufficient_funds", "The agent wallet cannot cover this amount."),
        WalletFailure.TopUpMismatch => Result.Fail<TopUpOutcome>("idempotency.conflict", "This Idempotency-Key was already used with different details."),
        WalletFailure.ConcurrentUpdate => Result.Fail<TopUpOutcome>("wallet.concurrent_update", "Please retry."),
        _ => Result.Fail<TopUpOutcome>("wallet.error", "The top-up failed."),
    };
}