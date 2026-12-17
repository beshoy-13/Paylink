using PayLink.SharedKernel;

namespace PayLink.Accounts;

public interface ICardGateway
{
    Task<bool> ChargeAsync(Guid topUpId, string cardToken, Money amount);
}