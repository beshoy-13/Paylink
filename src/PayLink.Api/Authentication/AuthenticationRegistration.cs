using System.Text;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace PayLink.Api.Authentication;

public sealed class LoginRateLimitOptions
{
    public int PermitLimit { get; init; } = 20;
    public int WindowSeconds { get; init; } = 60;
}

public static class AuthenticationRegistration
{
    public const string LoginPolicy = "login";

    public static IServiceCollection AddPayLinkAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        bool skipConfigurationValidation = false,
        bool allowPlaceholderKey = false)
    {
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        if (!skipConfigurationValidation)
            jwt.Validate(allowPlaceholderKey);

        services.AddSingleton(jwt);
        services.AddScoped<ITokenService, TokenService>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(bearer =>
            {
                bearer.MapInboundClaims = true;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                    RequireSignedTokens = true,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = System.Security.Claims.ClaimTypes.NameIdentifier,
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role
                };
            });

        var rateLimit = configuration.GetSection("Authentication:LoginRateLimit")
            .Get<LoginRateLimitOptions>() ?? new LoginRateLimitOptions();
        if (rateLimit.PermitLimit <= 0 || rateLimit.WindowSeconds <= 0)
            throw new InvalidOperationException(
                "Authentication:LoginRateLimit must have positive PermitLimit and WindowSeconds.");

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = rateLimit.PermitLimit,
                        Window = TimeSpan.FromSeconds(rateLimit.WindowSeconds),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));
        });

        return services;
    }
}