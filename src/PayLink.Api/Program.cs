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

const string temporaryAuthenticationScheme = "PayLinkFailClosed";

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
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddAccountsModule(builder.Configuration);
builder.Services.AddBillerIntegration(builder.Configuration);
builder.Services.AddBillerCallbacks();

var app = builder.Build();

// Apply pending EF Core migrations automatically.
using (var scope = app.Services.CreateScope())
{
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