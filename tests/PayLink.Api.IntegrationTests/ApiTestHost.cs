using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PayLink.Api.IntegrationTests;

internal static class ApiTestHost
{
    private const string TestAuthenticationScheme = "IntegrationTest";

    internal const string TestJwtIssuer = "paylink-test-issuer";
    internal const string TestJwtAudience = "paylink-test-audience";
    internal const string TestJwtKey = "paylink-test-signing-key-with-at-least-32-bytes";

    // Seeded test account used when a test does not pass its own account ID.
    private static readonly Guid DefaultAccountId =
        Guid.Parse("b0000000-0000-0000-0000-000000000002");

    public static WebApplicationFactory<Program> CreateFactory(
        bool authenticate = false,
        string? role = null,
        Guid? accountId = null,
        Action<IServiceCollection>? configureServices = null,
        Action<IServiceCollection>? configure = null,
        int loginPermitLimit = 20,
        IDictionary<string, string?>? configuration = null) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");

                builder.UseSetting("Jwt:Issuer", TestJwtIssuer);
                builder.UseSetting("Jwt:Audience", TestJwtAudience);
                builder.UseSetting("Jwt:Key", TestJwtKey);
                builder.UseSetting("Jwt:AccessTokenMinutes", "15");

                builder.UseSetting(
                    "Authentication:LoginRateLimit:PermitLimit",
                    loginPermitLimit.ToString(CultureInfo.InvariantCulture));

                // Tests that need a schema migrate their own container.
                builder.UseSetting("Database:MigrateOnStartup", "false");

                if (configuration is not null)
                {
                    foreach (KeyValuePair<string, string?> setting in configuration)
                    {
                        builder.UseSetting(setting.Key, setting.Value);
                    }
                }

                builder.ConfigureTestServices(services =>
                {
                    services.AddLogging(logging => logging.ClearProviders());

                    // Allow individual tests to replace or configure services.
                    configureServices?.Invoke(services);
                    configure?.Invoke(services);

                    if (authenticate)
                    {
                        services
                            .AddAuthentication(options =>
                            {
                                options.DefaultAuthenticateScheme = TestAuthenticationScheme;
                                options.DefaultChallengeScheme = TestAuthenticationScheme;
                                options.DefaultForbidScheme = TestAuthenticationScheme;
                            })
                            .AddScheme<
                                IntegrationTestAuthenticationOptions,
                                IntegrationTestAuthenticationHandler>(
                                TestAuthenticationScheme,
                                options =>
                                {
                                    options.Role = role;
                                    options.AccountId = accountId ?? DefaultAccountId;
                                });
                    }
                });
            });
}

internal sealed class IntegrationTestAuthenticationOptions : AuthenticationSchemeOptions
{
    public string? Role { get; set; }

    public Guid? AccountId { get; set; }
}

internal sealed class IntegrationTestAuthenticationHandler(
    IOptionsMonitor<IntegrationTestAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<IntegrationTestAuthenticationOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string accountId = Options.AccountId!.Value.ToString();

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, accountId)
        ];

        if (Options.Role is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, Options.Role));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}