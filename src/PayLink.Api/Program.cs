using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Api.Common;
using PayLink.Api.Infrastructure;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Billers;
using PayLink.Infrastructure.Persistence;
using PayLink.Payments;
using PayLink.SharedKernel;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddReconciliationModule();
builder.Services.AddFeesModule(builder.Configuration);
builder.Services.AddBillerCatalog(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentActor, HttpCurrentActor>();

// Dev/demo only: Auth:UseDevHeaders=true trusts X-Account-Id and X-Role headers.
bool useDevHeaders = builder.Configuration.GetValue<bool>("Auth:UseDevHeaders");
string temporaryAuthenticationScheme = useDevHeaders ? DevHeaderAuthenticationHandler.SchemeName : "PayLinkFailClosed";

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = temporaryAuthenticationScheme;
        options.DefaultChallengeScheme = temporaryAuthenticationScheme;
        options.DefaultForbidScheme = temporaryAuthenticationScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, TemporaryFailClosedAuthenticationHandler>(
        "PayLinkFailClosed",
        _ => { })
    .AddScheme<AuthenticationSchemeOptions, DevHeaderAuthenticationHandler>(
        DevHeaderAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAuthorization();

// Each module owner adds ONE line when their module is ready:
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddAccountsModule(builder.Configuration);
builder.Services.AddBillerIntegration(builder.Configuration);
builder.Services.AddBillerCallbacks();

var app = builder.Build();

// Apply pending EF Core migrations at startup unless turned off (integration tests do).
if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PayLinkDbContext>();
    db.Database.Migrate();
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }

internal sealed class DevHeaderAuthenticationHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevHeaders";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? accountId = Request.Headers["X-Account-Id"];
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, accountId),
            new(System.Security.Claims.ClaimTypes.Role, Request.Headers["X-Role"].FirstOrDefault() ?? "Customer")
        };
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}