using PayLink.Accounts;
using PayLink.Api.Authentication;
using PayLink.Api.Common;
using PayLink.Api.Infrastructure;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure;
using PayLink.Infrastructure.Billers;
using PayLink.Infrastructure.Bootstrap;
using PayLink.Payments;
using PayLink.SharedKernel;

using Swashbuckle.AspNetCore.SwaggerUI;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi(options => options.AddBearerSecurity());
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions.Remove("traceId"));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddReconciliationModule();
builder.Services.AddFeesModule(builder.Configuration);
builder.Services.AddBillerCatalog(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentActor, HttpCurrentActor>();

builder.Services.AddPayLinkAuthentication(
    builder.Configuration,
    skipConfigurationValidation: builder.Environment.IsEnvironment("Testing"),
    allowPlaceholderKey: builder.Environment.IsDevelopment());

builder.Services.AddAuthorization();

// Each module owner adds ONE line when their module is ready:
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddAccountsModule(builder.Configuration);
builder.Services.AddBillerIntegration(builder.Configuration);
builder.Services.AddBillerCallbacks();

var app = builder.Build();

await app.Services.MigrateAndSeedAsync(builder.Configuration);

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Swagger UI renders the OpenAPI document produced by ASP.NET Core OpenAPI.
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "PayLink API v1");
    });
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }