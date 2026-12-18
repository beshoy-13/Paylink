using PayLink.Accounts;
using PayLink.Payments;

namespace PayLink.Fraud;

public sealed class AccountStatusRule(IFraudActivityStore store) : FraudRule
{
    protected override async Task<FraudAssessmentDecision?> CheckAsync(
        FraudCheckContext ctx, CancellationToken ct)
    {
        FraudAccountSnapshot? account = await store.GetAccountAsync(ctx.Request.AccountId, ct);
        if (account is null)
            return FraudAssessmentDecision.Deny("the account was not found.");
        if (account.Status == AccountStatus.Blocked)
            return FraudAssessmentDecision.Deny("account blocked");

        ctx.Account = account;
        return null;
    }
}