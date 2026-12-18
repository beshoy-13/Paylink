using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

using Microsoft.IdentityModel.Tokens;

using PayLink.Accounts;
using PayLink.Api.Authentication;

namespace PayLink.Api.Tests;

public sealed class TokenServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid AccountId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static JwtOptions Options => new()
    {
        Issuer = "paylink-tests",
        Audience = "paylink-api-tests",
        Key = new string('k', 40),
        AccessTokenMinutes = 15
    };

    [Fact]
    public void Issue_AddsIdentityRoleJtiAndIatClaims()
    {
        var service = new TokenService(Options, new FixedTimeProvider(Now));

        var accessToken = service.Issue(new AuthenticatedAccount(AccountId, "user@example.com", AccountRole.Customer));
        var (principal, jwt) = ReadToken(accessToken.Value, Options);

        Assert.Equal("Bearer", accessToken.TokenType);
        Assert.Equal(AccountId.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal("Customer", principal.FindFirst(ClaimTypes.Role)?.Value);
        Assert.False(string.IsNullOrWhiteSpace(principal.FindFirst("jti")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(principal.FindFirst("iat")?.Value));
    }

    [Fact]
    public void Issue_UsesConfiguredIssuerAudienceLifetimeAndTimeProvider()
    {
        var service = new TokenService(Options, new FixedTimeProvider(Now));

        var accessToken = service.Issue(new AuthenticatedAccount(AccountId, "user@example.com", AccountRole.Agent));
        var (_, jwt) = ReadToken(accessToken.Value, Options);

        Assert.Equal(Options.Issuer, jwt.Issuer);
        Assert.Contains(Options.Audience, jwt.Audiences);
        Assert.Equal(Now.AddMinutes(Options.AccessTokenMinutes), accessToken.ExpiresAtUtc);
        Assert.Equal(accessToken.ExpiresAtUtc.UtcDateTime, jwt.ValidTo, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Issue_SignsWithConfiguredKey()
    {
        var service = new TokenService(Options, new FixedTimeProvider(Now));
        var accessToken = service.Issue(new AuthenticatedAccount(AccountId, "user@example.com", AccountRole.Admin));

        var validation = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = false,
            ValidateIssuerSigningKey = true,
            ValidIssuer = Options.Issuer,
            ValidAudience = Options.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Options.Key)),
            ClockSkew = TimeSpan.Zero
        };

        var principal = new JwtSecurityTokenHandler().ValidateToken(accessToken.Value, validation, out _);
        Assert.Equal(AccountId.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
    }

    [Fact]
    public void Validate_RejectsTokenSignedWithDifferentKey()
    {
        var service = new TokenService(Options, new FixedTimeProvider(Now));
        var accessToken = service.Issue(new AuthenticatedAccount(AccountId, "user@example.com", AccountRole.Customer));

        var validation = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('x', 40)))
        };

        Assert.ThrowsAny<SecurityTokenException>(
            () => new JwtSecurityTokenHandler().ValidateToken(accessToken.Value, validation, out _));
    }

    [Fact]
    public void JwtOptions_RejectsMissingOrShortKey()
    {
        var missing = new JwtOptions { Issuer = "issuer", Audience = "audience", Key = string.Empty };
        var shortKey = new JwtOptions { Issuer = "issuer", Audience = "audience", Key = new string('k', 31) };

        Assert.Throws<InvalidOperationException>(() => missing.Validate());
        Assert.Throws<InvalidOperationException>(() => shortKey.Validate());
        Options.Validate();
    }

    [Fact]
    public void JwtOptions_RejectsPlaceholderKey_UnlessExplicitlyAllowed()
    {
        var placeholder = new JwtOptions
        {
            Issuer = "issuer",
            Audience = "audience",
            Key = "change_me_at_least_32_bytes_long_dummy_key_value"
        };

        Assert.Throws<InvalidOperationException>(() => placeholder.Validate());
        placeholder.Validate(allowPlaceholderKey: true);      // Development: no exception
    }

    private static (ClaimsPrincipal Principal, JwtSecurityToken Token) ReadToken(string token, JwtOptions options)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            ValidateIssuerSigningKey = false,
            RequireSignedTokens = false,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key))
        }, out var validatedToken);

        var jwt = Assert.IsType<JwtSecurityToken>(validatedToken);
        var signingKey = Assert.IsType<SymmetricSecurityKey>(jwt.SigningKey);
        Assert.Equal(Encoding.UTF8.GetBytes(options.Key), signingKey.Key);
        return (principal, jwt);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}