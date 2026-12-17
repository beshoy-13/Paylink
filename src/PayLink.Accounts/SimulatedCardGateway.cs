using PayLink.SharedKernel;

namespace PayLink.Accounts;

public sealed class SimulatedCardGateway : ICardGateway
{
    public const string DeclinedToken = "tok_decline";

    public Task<bool> ChargeAsync(string cardToken, Money amount)
        => Task.FromResult(!string.IsNullOrWhiteSpace(cardToken) && cardToken != DeclinedToken);
}