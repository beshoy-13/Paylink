using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration;

public sealed class ElectroCoAdapter(HttpClient httpClient) : IBillerAdapter
{
    private const string MeterField = "meterNumber";

    public string BillerCode => "ELECTROCO";

    public async Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default)
    {
        string meterNumber = Uri.EscapeDataString(request.Fields[MeterField]);

        try
        {
            using HttpResponseMessage response = await httpClient.GetAsync($"bills/{meterNumber}", cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new BillInquiryResult(false, Money.Zero, "Bill not found");
            }

            response.EnsureSuccessStatusCode();

            BillResponse bill = (await response.Content.ReadFromJsonAsync<BillResponse>(cancellationToken))!;

            return new BillInquiryResult(true, Money.Of(bill.Amount), null);
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return new BillInquiryResult(false, Money.Zero, "Biller unreachable");
        }
    }

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        PaymentBody body = new(request.PaymentReference, request.Fields[MeterField], request.Amount.Amount);

        return ReadPaymentAsync(() => httpClient.PostAsJsonAsync("payments", body, cancellationToken), cancellationToken);
    }

    public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
    {
        string reference = Uri.EscapeDataString(paymentReference);

        return ReadPaymentAsync(() => httpClient.GetAsync($"payments/{reference}", cancellationToken), cancellationToken);
    }

    private static async Task<BillerPaymentResult> ReadPaymentAsync(
        Func<Task<HttpResponseMessage>> send,
        CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await send();

            response.EnsureSuccessStatusCode();

            PaymentReply reply = (await response.Content.ReadFromJsonAsync<PaymentReply>(cancellationToken))!;

            BillerPaymentStatus status = reply.Status switch
            {
                "succeeded" => BillerPaymentStatus.Succeeded,
                "refused" => BillerPaymentStatus.Refused,
                _ => BillerPaymentStatus.Unknown
            };

            return new BillerPaymentResult(status, reply.BillerReference, reply.Reason);
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return new BillerPaymentResult(BillerPaymentStatus.Unknown, null, "No usable answer from biller");
        }
    }

    private static bool IsBillerFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException or OperationCanceledException
        && !cancellationToken.IsCancellationRequested;

    private sealed record BillResponse(string MeterNumber, decimal Amount);

    private sealed record PaymentBody(string PaymentReference, string MeterNumber, decimal Amount);

    private sealed record PaymentReply(string PaymentReference, string Status, string? BillerReference, string? Reason);
}