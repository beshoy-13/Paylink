using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using PayLink.SharedKernel;

namespace PayLink.BillerIntegration;

public sealed class ElectroCoAdapter(HttpClient httpClient) : IBillerAdapter
{
    private const string MeterField = "meterNumber";
    private const string NotFoundStatus = "not_found";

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

            ElectroCoBill? bill = await response.Content.ReadFromJsonAsync<ElectroCoBill>(cancellationToken);

            if (bill?.Amount is null)
            {
                return new BillInquiryResult(false, Money.Zero, "Biller returned no amount");
            }

            return new BillInquiryResult(true, Money.Of(bill.Amount.Value), null);
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return new BillInquiryResult(false, Money.Zero, "Biller unreachable");
        }
    }

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        ElectroCoPaymentBody body = new(request.PaymentReference, request.Fields[MeterField], request.Amount.Amount);

        return ReadPaymentAsync(
            () => httpClient.PostAsJsonAsync("payments", body, cancellationToken),
            false,
            cancellationToken);
    }

    public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default)
    {
        string reference = Uri.EscapeDataString(paymentReference);

        return ReadPaymentAsync(
            () => httpClient.GetAsync($"payments/{reference}", cancellationToken),
            true,
            cancellationToken);
    }

    private static async Task<BillerPaymentResult> ReadPaymentAsync(
        Func<Task<HttpResponseMessage>> send,
        bool noSuchPaymentMeansNotFound,
        CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await send();

            if (noSuchPaymentMeansNotFound && response.StatusCode == HttpStatusCode.NotFound)
            {
                ElectroCoPaymentReply? missing = await response.Content.ReadFromJsonAsync<ElectroCoPaymentReply>(cancellationToken);

                return missing?.Status == NotFoundStatus
                    ? new BillerPaymentResult(BillerPaymentStatus.NotFound, null, missing.Reason ?? "Payment not found at biller")
                    : NoUsableAnswer();
            }

            response.EnsureSuccessStatusCode();

            ElectroCoPaymentReply? reply = await response.Content.ReadFromJsonAsync<ElectroCoPaymentReply>(cancellationToken);

            if (reply is null)
            {
                return NoUsableAnswer();
            }

            BillerPaymentStatus status = reply.Status switch
            {
                "succeeded" => BillerPaymentStatus.Succeeded,
                "refused" => BillerPaymentStatus.Refused,
                "accepted" or "processing" or "pending" => BillerPaymentStatus.Accepted,
                NotFoundStatus => BillerPaymentStatus.NotFound,
                _ => BillerPaymentStatus.Unknown
            };

            return new BillerPaymentResult(status, reply.BillerReference, reply.Reason);
        }
        catch (Exception exception) when (IsBillerFailure(exception, cancellationToken))
        {
            return NoUsableAnswer();
        }
    }

    private static BillerPaymentResult NoUsableAnswer() =>
        new(BillerPaymentStatus.Unknown, null, "No usable answer from biller");

    private static bool IsBillerFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException or OperationCanceledException
        && !cancellationToken.IsCancellationRequested;
}