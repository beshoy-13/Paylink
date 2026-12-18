using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

using Microsoft.IdentityModel.Tokens;

using PayLink.Accounts;

namespace PayLink.Api.Authentication;

public sealed class TokenService(JwtOptions options, TimeProvider clock) : ITokenService
{
    private const string BearerTokenType = "Bearer";

    public AccessToken Issue(AuthenticatedAccount account)
    {
        var now = clock.GetUtcNow();
        var expiresAtUtc = now.AddMinutes(options.AccessTokenMinutes);

        Claim[] claims =
        [
            new(ClaimTypes.NameIdentifier, account.Id.ToString("D")),
            new(ClaimTypes.Role, account.Role.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("D")),
            new(JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)
        ];

        // Keep the full ClaimTypes URIs in the JWT so HttpCurrentActor and role checks find them.
        var handler = new JwtSecurityTokenHandler { OutboundClaimTypeMap = new Dictionary<string, string>() };
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = options.Issuer,
            Audience = options.Audience,
            NotBefore = now.UtcDateTime,
            Expires = expiresAtUtc.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)), SecurityAlgorithms.HmacSha256)
        });

        return new AccessToken(handler.WriteToken(token), BearerTokenType, expiresAtUtc);
    }
}