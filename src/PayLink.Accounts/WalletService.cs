using PayLink.Accounts;
using PayLink.SharedKernel;

namespace PayLink.Accounts;

internal sealed class WalletService : IWalletOperations
{
    private readonly IWalletRepository _repository;

    public WalletService(IWalletRepository repository)
    {
        _repository = repository;
    }

    public Task<WalletBalances?> GetBalancesAsync(Guid walletId)
        => throw new NotImplementedException();

    public Task<WalletResult> PlaceHoldAsync(Guid walletId, Guid paymentId, Money total)
        => throw new NotImplementedException();

    public Task<WalletResult> ReleaseHoldAsync(Guid paymentId)
        => throw new NotImplementedException();

    public Task<WalletResult> CompleteHoldAsync(
        Guid paymentId, Money billAmount, Money fee, Money commission, Guid? agentId)
        => throw new NotImplementedException();

    public Task<WalletResult> TopUpAsync(
        Guid topUpId, Guid walletId, Money amount, TopUpMethod method,
        Guid? agentId, string? reference)
        => throw new NotImplementedException();
}