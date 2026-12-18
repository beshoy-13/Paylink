using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration;

public sealed class TopUpNetAdapter(HttpClient httpClient) : IBillerAdapter
{
    private const string PhoneField = "phoneNumber";
    private const string LandlineField = "landlineNumber";
    private const string NotFoundStatus = "not_found";

    public string BillerCode => "TOPUPNET";

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BillInquiryResult(false, Money.Zero, "Top-up services have no bill to look up"));

    public async Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        string? subscriber = Field(request, PhoneField) ?? Field(request, LandlineField);

        if (string.IsNullOrWhiteSpace(subscriber))
        {
            return new BillerPaymentResult(BillerPaymentStatus.Refused, null, "Subscriber number is missing");
        }

        TopUpNetPaymentBody body = new(request.PaymentReference, subscriber, request.Amount.Amount);

        try
        {
            using HttpResponseMessage response = await httpClient.PostAsJsonAsync("topups", body, cancellationToken);

            response.EnsureSuccessStatusCode();

            TopUpNetReply? reply = await ReadReplyAsync(response, cancellationToken);

            if (reply is null)
            {
                return NoUsableAnswer();
            }

            return reply.Status switch
            {
                "accepted" => new BillerPaymentResult(BillerPaymentStatus.Accepted, reply.TopUpId, null),
                "refused" => new BillerPaymentResult(BillerPaymentStatus.Refused, null, reply.Reason ?? "Refused by biller"),
                _ => NoUsableAnswer()
            };
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return NoUsableAnswer();
        }
    }

    public async Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
    {
        string reference = Uri.EscapeDataString(paymentReference);

        try
        {
            using HttpResponseMessage response = await httpClient.GetAsync($"topups/{reference}", cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                TopUpNetReply? missing = await ReadReplyAsync(response, cancellationToken);

                return missing is not null && missing.Status == NotFoundStatus
                    ? new BillerPaymentResult(BillerPaymentStatus.Refused, null, missing.Reason ?? "Top-up not found")
                    : NoUsableAnswer();
            }

            response.EnsureSuccessStatusCode();

            TopUpNetReply? reply = await ReadReplyAsync(response, cancellationToken);

            if (reply is null)
            {
                return NoUsableAnswer();
            }

            return reply.Status switch
            {
                "success" => new BillerPaymentResult(BillerPaymentStatus.Succeeded, reply.TopUpId, null),
                "failed" => new BillerPaymentResult(BillerPaymentStatus.Refused, reply.TopUpId, reply.Reason ?? "Top-up failed at biller"),
                "pending" => new BillerPaymentResult(BillerPaymentStatus.Accepted, reply.TopUpId, null),
                _ => NoUsableAnswer()
            };
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return NoUsableAnswer();
        }
    }

    private static async Task<TopUpNetReply?> ReadReplyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string text = await response.Content.ReadAsStringAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(text)
            ? null
            : JsonSerializer.Deserialize<TopUpNetReply>(text, JsonSerializerOptions.Web);
    }

    private static string? Field(BillerPaymentRequest request, string name) =>
        request.Fields.TryGetValue(name, out string? value) ? value : null;

    private static BillerPaymentResult NoUsableAnswer() =>
        new(BillerPaymentStatus.Unknown, null, "No usable answer from biller");

    private static bool IsBillerFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException or OperationCanceledException
        && !cancellationToken.IsCancellationRequested;
}