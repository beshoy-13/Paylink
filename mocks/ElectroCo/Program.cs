using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var slowDelay = TimeSpan.FromSeconds(app.Configuration.GetValue("SlowDelaySeconds", 12));

var bills = new Dictionary<string, decimal>
{
    ["12345"] = 350.00m,
    ["55555"] = 100.00m,
    ["99999"] = 350.00m
};

const string RefusedMeter = "55555";
const string SlowMeter = "99999";

var payments = new ConcurrentDictionary<string, PaymentResponse>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/bills/{meterNumber}", (string meterNumber) =>
    bills.TryGetValue(meterNumber, out decimal amount)
        ? Results.Ok(new BillResponse(meterNumber, amount))
        : Results.NotFound());

app.MapPost("/payments", async (PaymentRequest request) =>
{
    PaymentResponse response = payments.GetOrAdd(request.PaymentReference, _ => Process(request));

    if (request.MeterNumber == SlowMeter)
    {
        await Task.Delay(slowDelay);
    }

    return Results.Ok(response);
});

app.MapGet("/payments/{paymentReference}", (string paymentReference) =>
    payments.TryGetValue(paymentReference, out PaymentResponse? response)
        ? Results.Ok(response)
        : Results.Json(
            new PaymentResponse(paymentReference, "not_found", null, "Payment not found"),
            statusCode: StatusCodes.Status404NotFound));

app.Run();

PaymentResponse Process(PaymentRequest request)
{
    if (!bills.TryGetValue(request.MeterNumber, out decimal amount))
    {
        return Refuse(request, "Meter not found");
    }

    if (request.MeterNumber == RefusedMeter)
    {
        return Refuse(request, "Payment refused by biller");
    }

    if (request.Amount != amount)
    {
        return Refuse(request, "Amount does not match the bill");
    }

    return new PaymentResponse(request.PaymentReference, "succeeded", $"EC-{Guid.NewGuid():N}", null);
}

static PaymentResponse Refuse(PaymentRequest request, string reason) =>
    new(request.PaymentReference, "refused", null, reason);

record BillResponse(string MeterNumber, decimal Amount);

record PaymentRequest(string PaymentReference, string MeterNumber, decimal Amount);

record PaymentResponse(string PaymentReference, string Status, string? BillerReference, string? Reason);