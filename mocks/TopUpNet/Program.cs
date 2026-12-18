using System.Collections.Concurrent;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
var app = builder.Build();

var behavior = new MockBehavior
{
    CallbackDelayMs = app.Configuration.GetValue("Mock:CallbackDelayMs", 3000),
    Mode = Enum.Parse<CallbackMode>(app.Configuration.GetValue("Mock:CallbackMode", "Success")!, true)
};

string callbackUrl = app.Configuration.GetValue("Mock:CallbackUrl", "http://localhost:8080/api/v1/callbacks/topupnet")!;
var clientFactory = app.Services.GetRequiredService<IHttpClientFactory>();
var topUps = new ConcurrentDictionary<string, TopUp>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/admin/behavior", () => Results.Ok(behavior));

app.MapPut("/admin/behavior", (BehaviorUpdate update) =>
{
    behavior.CallbackDelayMs = update.CallbackDelayMs ?? behavior.CallbackDelayMs;
    behavior.Mode = update.Mode ?? behavior.Mode;

    return Results.Ok(behavior);
});

app.MapPost("/admin/callbacks/{reference}/resend", async (string reference) =>
{
    if (!topUps.TryGetValue(reference, out TopUp? topUp) || topUp.Status == "pending")
    {
        return Results.NotFound();
    }

    await SendAsync(topUp);

    return Results.Ok();
});

app.MapPost("/topups", (TopUpRequest request) =>
{
    bool hasTarget = !string.IsNullOrWhiteSpace(request.PhoneNumber) || !string.IsNullOrWhiteSpace(request.LandlineNumber);

    if (string.IsNullOrWhiteSpace(request.Reference) || !hasTarget || request.Amount < 10m)
    {
        return Results.BadRequest(new TopUpReply("refused", null, "Invalid top-up request"));
    }

    string reference = request.Reference;
    TopUp created = new(reference, $"TN-{Guid.NewGuid():N}", $"EVT-{Guid.NewGuid():N}");

    if (topUps.TryAdd(reference, created))
    {
        Schedule(created);
    }

    return Results.Accepted(value: new TopUpReply("accepted", topUps[reference].TransactionId, null));
});

app.MapGet("/topups/{reference}", (string reference) =>
    topUps.TryGetValue(reference, out TopUp? topUp)
        ? Results.Ok(new TopUpReply(topUp.Status, topUp.TransactionId, null))
        : Results.NotFound(new TopUpReply("not_found", null, "Payment not found")));

app.Run();

void Schedule(TopUp topUp)
{
    if (behavior.Mode == CallbackMode.None)
    {
        return;
    }

    _ = Task.Run(async () =>
    {
        await Task.Delay(behavior.CallbackDelayMs);

        topUp.Status = behavior.Mode == CallbackMode.Failed ? "failed" : "success";

        await SendAsync(topUp);

        if (behavior.Mode == CallbackMode.Duplicate)
        {
            await SendAsync(topUp);
        }
    });
}

async Task SendAsync(TopUp topUp)
{
    HttpClient client = clientFactory.CreateClient();
    CallbackPayload payload = new(
        topUp.EventId,
        topUp.Reference,
        topUp.TransactionId,
        topUp.Status,
        topUp.Status == "failed" ? "Top-up failed at TopUpNet" : null);

    for (int attempt = 0; attempt < 3; attempt++)
    {
        try
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(callbackUrl, payload);

            if (response.IsSuccessStatusCode)
            {
                return;
            }
        }
        catch (HttpRequestException)
        {
        }

        await Task.Delay(1000);
    }
}

enum CallbackMode
{
    Success,
    Failed,
    Duplicate,
    None
}

class MockBehavior
{
    public int CallbackDelayMs { get; set; }
    public CallbackMode Mode { get; set; }
}

class TopUp(string reference, string transactionId, string eventId)
{
    public string Reference { get; } = reference;
    public string TransactionId { get; } = transactionId;
    public string EventId { get; } = eventId;
    public string Status { get; set; } = "pending";
}

record BehaviorUpdate(int? CallbackDelayMs, CallbackMode? Mode);

record TopUpRequest(string? Reference, string? PhoneNumber, string? LandlineNumber, decimal Amount);

record TopUpReply(string Status, string? TransactionId, string? Reason);

record CallbackPayload(string EventId, string Reference, string TransactionId, string Status, string? Reason);