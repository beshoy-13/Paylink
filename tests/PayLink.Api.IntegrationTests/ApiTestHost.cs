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

    public static WebApplicationFactory<Program> CreateFactory(bool authenticate = false, string? role = null,
            Action<IServiceCollection>? configure = null) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    public static WebApplicationFactory<Program> CreateFactory(
        bool authenticate = false,
        string? role = null,
        Action<IServiceCollection>? configureServices = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddLogging(logging => logging.ClearProviders());

                //swap services without touching existing tests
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
                        .AddScheme<IntegrationTestAuthenticationOptions, IntegrationTestAuthenticationHandler>(
                            TestAuthenticationScheme,
                            options => options.Role = role);
                }

                configureServices?.Invoke(services);
            }));
}

internal sealed class IntegrationTestAuthenticationOptions : AuthenticationSchemeOptions
{
    public string? Role { get; set; }
}

internal sealed class IntegrationTestAuthenticationHandler(
    IOptionsMonitor<IntegrationTestAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<IntegrationTestAuthenticationOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, "integration-test-user")];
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