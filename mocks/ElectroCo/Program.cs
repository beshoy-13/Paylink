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

app.MapGet("/v2/bills/{customerNumber}", (string customerNumber) =>
    bills.TryGetValue(customerNumber, out decimal amountDue)
        ? Results.Ok(new BillResponse(customerNumber, amountDue))
        : Results.NotFound());

app.MapPost("/v2/payments", async (PaymentRequest request) =>
{
    PaymentResponse response = payments.GetOrAdd(request.Reference, _ => Process(request));

    if (request.CustomerNumber == SlowMeter)
    {
        await Task.Delay(slowDelay);
    }

    return Results.Ok(response);
});

app.MapGet("/v2/payments/{reference}", (string reference) =>
    payments.TryGetValue(reference, out PaymentResponse? response)
        ? Results.Ok(response)
        : Results.Json(
            new PaymentResponse(reference, "NOT_FOUND", null, "Payment not found"),
            statusCode: StatusCodes.Status404NotFound));

app.Run();

PaymentResponse Process(PaymentRequest request)
{
    if (!bills.TryGetValue(request.CustomerNumber, out decimal amountDue))
    {
        return Reject(request, "Meter not found");
    }

    if (request.CustomerNumber == RefusedMeter)
    {
        return Reject(request, "Payment refused by biller");
    }

    if (request.Amount != amountDue)
    {
        return Reject(request, "Amount does not match the bill");
    }

    return new PaymentResponse(request.Reference, "SUCCESS", $"EC-{Guid.NewGuid():N}", null);
}

static PaymentResponse Reject(PaymentRequest request, string message) =>
    new(request.Reference, "REJECTED", null, message);

record BillResponse(string CustomerNumber, decimal AmountDue);

record PaymentRequest(string Reference, string CustomerNumber, decimal Amount);

record PaymentResponse(string Reference, string Result, string? TransactionId, string? Message);