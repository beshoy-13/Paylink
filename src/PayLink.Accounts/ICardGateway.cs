using PayLink.SharedKernel;

namespace PayLink.Accounts;

public interface ICardGateway
{
    Task<bool> ChargeAsync(string cardToken, Money amount);
}