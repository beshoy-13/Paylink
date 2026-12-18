using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
var app = builder.Build();

var behavior = new MockBehavior
{
    DelayMinMs = app.Configuration.GetValue("Mock:DelayMinMs", 0),
    DelayMaxMs = app.Configuration.GetValue("Mock:DelayMaxMs", 0),
    TimeoutMs = app.Configuration.GetValue("Mock:TimeoutMs", 30000),
    Mode = Enum.Parse<FailureMode>(app.Configuration.GetValue("Mock:Mode", "None")!, true)
};

XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";

var bills = new Dictionary<string, decimal>
{
    ["20001"] = 100.00m,
    ["20002"] = 250.50m
};

var payments = new ConcurrentDictionary<string, XElement>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/admin/behavior", () => Results.Ok(behavior));

app.MapPut("/admin/behavior", (BehaviorUpdate update) =>
{
    behavior.DelayMinMs = update.DelayMinMs ?? behavior.DelayMinMs;
    behavior.DelayMaxMs = update.DelayMaxMs ?? behavior.DelayMaxMs;
    behavior.TimeoutMs = update.TimeoutMs ?? behavior.TimeoutMs;
    behavior.Mode = update.Mode ?? behavior.Mode;

    return Results.Ok(behavior);
});

app.MapPost("/aquaco", async Task<IResult> (HttpContext context) =>
{
    try
    {
        if (behavior.DelayMaxMs > 0)
        {
            int delay = Random.Shared.Next(Math.Min(behavior.DelayMinMs, behavior.DelayMaxMs), behavior.DelayMaxMs + 1);
            await Task.Delay(delay, context.RequestAborted);
        }

        if (behavior.Mode == FailureMode.Timeout)
        {
            await Task.Delay(behavior.TimeoutMs, context.RequestAborted);
        }
    }
    catch (OperationCanceledException)
    {
        return Results.Empty;
    }

    if (behavior.Mode == FailureMode.Error)
    {
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }

    XDocument request;

    try
    {
        request = await XDocument.LoadAsync(context.Request.Body, LoadOptions.None, context.RequestAborted);
    }
    catch (XmlException)
    {
        return Results.BadRequest();
    }

    XElement? body = request.Descendants(soap + "Body").FirstOrDefault()?.Elements().FirstOrDefault();

    XElement? response = body?.Name.LocalName switch
    {
        "GetBillRequest" => GetBill(body),
        "PayBillRequest" => Pay(body),
        "GetPaymentStatusRequest" => GetStatus(body),
        _ => null
    };

    return response is null ? Results.BadRequest() : Results.Content(Wrap(response), "text/xml");
});

app.Run();

XElement GetBill(XElement request)
{
    string customer = request.Element("CustomerNumber")?.Value ?? "";

    return bills.TryGetValue(customer, out decimal amount)
        ? new XElement("GetBillResponse", new XElement("Status", "OK"), new XElement("Amount", Format(amount)))
        : new XElement("GetBillResponse", new XElement("Status", "NOT_FOUND"));
}

XElement Pay(XElement request)
{
    string reference = request.Element("PaymentReference")?.Value ?? "";

    return payments.GetOrAdd(reference, _ => Process(request));
}

XElement Process(XElement request)
{
    string customer = request.Element("CustomerNumber")?.Value ?? "";

    if (!bills.TryGetValue(customer, out decimal bill))
    {
        return Refuse("AQ-101", "Customer not found");
    }

    if (!decimal.TryParse(request.Element("Amount")?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount))
    {
        return Refuse("AQ-104", "Amount is invalid");
    }

    if (amount > bill)
    {
        return Refuse("AQ-102", "Amount exceeds the bill");
    }

    if (amount < bill)
    {
        return Refuse("AQ-103", "Partial payment is not supported");
    }

    return new XElement("PayBillResponse", new XElement("Status", "OK"), new XElement("TransactionId", $"AQ-{Guid.NewGuid():N}"));
}

XElement GetStatus(XElement request)
{
    string reference = request.Element("PaymentReference")?.Value ?? "";

    if (!payments.TryGetValue(reference, out XElement? payment))
    {
        return new XElement("GetPaymentStatusResponse", new XElement("Status", "NOT_FOUND"));
    }

    return new XElement("GetPaymentStatusResponse", payment.Elements());
}

XElement Refuse(string code, string message) =>
    new("PayBillResponse", new XElement("Status", "REFUSED"), new XElement("ErrorCode", code), new XElement("Message", message));

string Wrap(XElement response) =>
    new XDocument(new XElement(
        soap + "Envelope",
        new XAttribute(XNamespace.Xmlns + "soap", soap),
        new XElement(soap + "Body", response))).ToString(SaveOptions.DisableFormatting);

string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

enum FailureMode
{
    None,
    Error,
    Timeout
}

class MockBehavior
{
    public int DelayMinMs { get; set; }
    public int DelayMaxMs { get; set; }
    public int TimeoutMs { get; set; }
    public FailureMode Mode { get; set; }
}

record BehaviorUpdate(int? DelayMinMs, int? DelayMaxMs, int? TimeoutMs, FailureMode? Mode);