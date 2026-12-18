using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration;

public sealed class AquaCoAdapter(HttpClient httpClient) : IBillerAdapter
{
    private const string CustomerField = "customerNumber";
    private const string Endpoint = "aquaco";

    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";

    public string BillerCode => "AQUACO";

    public async Task<BillInquiryResult> InquireAsync(
        BillInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        XElement body = new("GetBillRequest", new XElement("CustomerNumber", request.Fields[CustomerField]));

        try
        {
            XElement reply = await SendAsync(body, "GetBillResponse", cancellationToken);
            string? status = reply.Element("Status")?.Value;

            if (status == "NOT_FOUND")
            {
                return new BillInquiryResult(false, Money.Zero, "Bill not found");
            }

            if (status != "OK")
            {
                throw new FormatException("Unrecognised bill status.");
            }

            if (!decimal.TryParse(
                reply.Element("Amount")?.Value,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out decimal amount))
            {
                return new BillInquiryResult(false, Money.Zero, "Biller returned no amount");
            }

            return new BillInquiryResult(true, Money.Of(amount), null);
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return new BillInquiryResult(false, Money.Zero, "Biller unreachable");
        }
    }

    public Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        XElement body = new(
            "PayBillRequest",
            new XElement("PaymentReference", request.PaymentReference),
            new XElement("CustomerNumber", request.Fields[CustomerField]),
            new XElement("Amount", request.Amount.Amount.ToString("0.00", CultureInfo.InvariantCulture)));

        return ReadPaymentAsync(body, "PayBillResponse", cancellationToken);
    }

    public Task<BillerPaymentResult> GetStatusAsync(
        string paymentReference,
        CancellationToken cancellationToken = default)
    {
        XElement body = new(
            "GetPaymentStatusRequest",
            new XElement("PaymentReference", paymentReference));

        return ReadPaymentAsync(body, "GetPaymentStatusResponse", cancellationToken);
    }

    private async Task<BillerPaymentResult> ReadPaymentAsync(
        XElement body,
        string responseName,
        CancellationToken cancellationToken)
    {
        try
        {
            XElement reply = await SendAsync(body, responseName, cancellationToken);

            string? transactionId = reply.Element("TransactionId")?.Value;
            string? errorCode = reply.Element("ErrorCode")?.Value;
            string? message = reply.Element("Message")?.Value;

            return reply.Element("Status")?.Value switch
            {
                "OK" => new BillerPaymentResult(BillerPaymentStatus.Succeeded, transactionId, null),
                "REFUSED" => new BillerPaymentResult(BillerPaymentStatus.Refused, null, Describe(errorCode, message)),
                "NOT_FOUND" => new BillerPaymentResult(BillerPaymentStatus.Unknown, null, "Payment status not found at biller"),
                _ => NoUsableAnswer()
            };
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return NoUsableAnswer();
        }
    }

    private async Task<XElement> SendAsync(
        XElement body,
        string responseName,
        CancellationToken cancellationToken)
    {
        XDocument envelope = new(new XElement(
            Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "soap", Soap),
            new XElement(Soap + "Body", body)));

        using StringContent content = new(
            envelope.ToString(SaveOptions.DisableFormatting),
            Encoding.UTF8,
            "text/xml");

        using HttpResponseMessage response = await httpClient.PostAsync(
            Endpoint,
            content,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        XDocument reply = XDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));

        return reply.Descendants(responseName).FirstOrDefault()
            ?? throw new FormatException($"Missing {responseName}.");
    }

    private static string Describe(string? errorCode, string? message) =>
        errorCode is null ? message ?? "Refused by biller" : $"{errorCode}: {message}";

    private static BillerPaymentResult NoUsableAnswer() =>
        new(BillerPaymentStatus.Unknown, null, "No usable answer from biller");

    private static bool IsBillerFailure(Exception exception, CancellationToken cancellationToken) =>
        (exception is HttpRequestException or XmlException or FormatException or OperationCanceledException)
        && !cancellationToken.IsCancellationRequested;
}