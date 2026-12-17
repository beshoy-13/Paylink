using PayLink.Accounts;
using PayLink.Api.Infrastructure;
using PayLink.BillerIntegration;
using PayLink.Infrastructure;
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();                       // RFC 9457 error bodies
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddInfrastructure(builder.Configuration);


// Each module owner adds ONE line when their module is ready:
// builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddAccountsModule(builder.Configuration);
builder.Services.AddBillerIntegration(builder.Configuration);


var app = builder.Build();

app.UseExceptionHandler();                                   // must be first
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthorization();                                      // add UseAuthentication() before it when JWT arrives
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }                             // keep: HealthTests needs it