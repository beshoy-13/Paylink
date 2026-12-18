using PayLink.Accounts;

namespace PayLink.Api.Authentication;

public sealed record AccessToken(string Value, string TokenType, DateTimeOffset ExpiresAtUtc);

public interface ITokenService
{
    AccessToken Issue(AuthenticatedAccount account);
}