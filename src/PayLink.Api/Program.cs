using Microsoft.AspNetCore.Authentication;

using PayLink.Accounts;
using PayLink.Api.Infrastructure;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Billers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();                       // RFC 9457 error bodies
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddReconciliationModule();
builder.Services.AddFeesModule(builder.Configuration);
builder.Services.AddBillerCatalog(builder.Configuration);

const string temporaryAuthenticationScheme = "PayLinkFailClosed";
// TODO: Replace this fail-closed scheme when the team's real authentication integration is available.
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = temporaryAuthenticationScheme;
        options.DefaultChallengeScheme = temporaryAuthenticationScheme;
        options.DefaultForbidScheme = temporaryAuthenticationScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, TemporaryFailClosedAuthenticationHandler>(
        temporaryAuthenticationScheme,
        _ => { });
builder.Services.AddAuthorization();

// Each module owner adds ONE line when their module is ready:
// builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddAccountsModule(builder.Configuration);


var app = builder.Build();

app.UseExceptionHandler();   // must be first
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }                             // keep: HealthTests needs it