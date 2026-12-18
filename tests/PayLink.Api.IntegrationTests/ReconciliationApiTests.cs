using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using PayLink.Api.Contracts.Reconciliation;
using PayLink.Reconciliation;
using PayLink.SharedKernel;

namespace PayLink.Api.IntegrationTests;

public sealed class ReconciliationApiTests
{
    private static readonly Guid BillerId = Guid.Parse("b0000000-0000-0000-0000-000000000001");
    private static readonly Guid PaymentId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid AccountId = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    [Fact]
    public async Task HardCase7_SupportUploadsFailedPaymentAndCanRetrieveDiscrepancy()
    {
        var repository = new InMemoryReconciliationRepository();
        var payments = new FailedPaymentReconciliationPort();

        using var factory = ApiTestHost.CreateFactory(
            authenticate: true,
            role: "Support",
            configureServices: services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IReconciliationRepository>();
                services.AddSingleton<IReconciliationRepository>(repository);
                services.RemoveAll<IPaymentReconciliationPort>();
                services.AddSingleton<IPaymentReconciliationPort>(payments);
                services.RemoveAll<IPaymentReconciliationStatePort>();
                services.AddSingleton<IPaymentReconciliationStatePort, InMemoryPaymentReconciliationStatePort>();
            });
        using var client = factory.CreateClient();

        using var uploadContent = CreateUploadContent();
        using var upload = await client.PostAsync("/api/v1/reconciliation/upload", uploadContent);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Assert.NotNull(upload.Headers.Location);
        ReconciliationUploadResponse uploaded =
            Assert.IsType<ReconciliationUploadResponse>(await upload.Content.ReadFromJsonAsync<ReconciliationUploadResponse>());
        Assert.False(uploaded.IsDuplicate);
        Assert.Equal(1, uploaded.DiscrepancyCount);
        Assert.Equal("Completed", uploaded.Status);

        using var itemsResponse = await client.GetAsync(
            $"/api/v1/reconciliation/{uploaded.RunId}/items?page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, itemsResponse.StatusCode);
        ReconciliationItemsResponse items =
            Assert.IsType<ReconciliationItemsResponse>(await itemsResponse.Content.ReadFromJsonAsync<ReconciliationItemsResponse>());
        ReconciliationItemResponse item = Assert.Single(items.Items);
        Assert.Equal(PaymentId, item.PaymentId);
        Assert.Equal("HARD-CASE-7", item.Reference);
        Assert.Equal("FailedInPayLink", item.MatchStatus);
        Assert.True(item.RequiresSupportReview);
        Assert.Equal(350m, item.InternalAmount);
        Assert.Equal(350m, item.SettlementAmount);

        using var runResponse = await client.GetAsync($"/api/v1/reconciliation/{uploaded.RunId}");
        Assert.Equal(HttpStatusCode.OK, runResponse.StatusCode);
        ReconciliationRunResponse run =
            Assert.IsType<ReconciliationRunResponse>(await runResponse.Content.ReadFromJsonAsync<ReconciliationRunResponse>());
        Assert.Equal(uploaded.RunId, run.RunId);
        Assert.Equal("Completed", run.Status);
        Assert.False(string.IsNullOrWhiteSpace(run.ReportReference));

        using var duplicateContent = CreateUploadContent();
        using var duplicate = await client.PostAsync("/api/v1/reconciliation/upload", duplicateContent);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        ReconciliationUploadResponse repeated =
            Assert.IsType<ReconciliationUploadResponse>(await duplicate.Content.ReadFromJsonAsync<ReconciliationUploadResponse>());
        Assert.True(repeated.IsDuplicate);
        Assert.Equal(uploaded.RunId, repeated.RunId);

        Assert.Equal(ReconciliationPaymentStatus.Failed, payments.Status);
        Assert.Equal(500m, payments.WalletBalance);
        Assert.Equal(3, payments.LedgerEntryCount);
    }

    [Fact]
    public async Task UnknownPayments_AreResolvedBySettlementPresence()
    {
        var payments = new UnknownPaymentReconciliationPort();

        using var factory = ApiTestHost.CreateFactory(
            authenticate: true,
            role: "Support",
            configureServices: services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IReconciliationRepository>();
                services.AddSingleton<IReconciliationRepository, InMemoryReconciliationRepository>();
                services.RemoveAll<IPaymentReconciliationPort>();
                services.AddSingleton<IPaymentReconciliationPort>(payments);
                services.RemoveAll<IPaymentReconciliationStatePort>();
                services.AddSingleton<IPaymentReconciliationStatePort>(payments);
            });
        using var client = factory.CreateClient();

        using var uploadContent = CreateUploadContent(
            "reference,amount,status,date\n" +
            "LISTED-UNKNOWN,350.00,Completed,2026-03-20");
        using var upload = await client.PostAsync("/api/v1/reconciliation/upload", uploadContent);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        ReconciliationUploadResponse uploaded =
            Assert.IsType<ReconciliationUploadResponse>(await upload.Content.ReadFromJsonAsync<ReconciliationUploadResponse>());

        using var itemsResponse = await client.GetAsync(
            $"/api/v1/reconciliation/{uploaded.RunId}/items?page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, itemsResponse.StatusCode);
        ReconciliationItemsResponse items =
            Assert.IsType<ReconciliationItemsResponse>(await itemsResponse.Content.ReadFromJsonAsync<ReconciliationItemsResponse>());
        Assert.Equal(
            ReconciliationMatchStatus.UnknownResolvedCompleted.ToString(),
            Assert.Single(items.Items, item => item.Reference == "LISTED-UNKNOWN").MatchStatus);
        Assert.Equal(
            ReconciliationMatchStatus.UnknownResolvedFailed.ToString(),
            Assert.Single(items.Items, item => item.Reference == "ABSENT-UNKNOWN").MatchStatus);
        Assert.Equal(ReconciliationPaymentStatus.Completed, payments.GetStatus("LISTED-UNKNOWN"));
        Assert.Equal(ReconciliationPaymentStatus.Failed, payments.GetStatus("ABSENT-UNKNOWN"));
    }

    [Fact]
    public async Task ReconciliationRun_CustomerRole_ReturnsForbidden()
    {
        using var factory = ApiTestHost.CreateFactory(authenticate: true, role: "Customer");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reconciliation/4b1f457b-c44a-4a2d-bb38-84bf272c58f8");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReconciliationRun_AdminRole_ReturnsNotFoundForUnknownRun()
    {
        using var factory = ApiTestHost.CreateFactory(
            authenticate: true,
            role: "Admin",
            configureServices: services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IReconciliationRepository>();
                services.AddSingleton<IReconciliationRepository, InMemoryReconciliationRepository>();
                services.RemoveAll<IPaymentReconciliationStatePort>();
                services.AddSingleton<IPaymentReconciliationStatePort, InMemoryPaymentReconciliationStatePort>();
            });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reconciliation/4b1f457b-c44a-4a2d-bb38-84bf272c58f8");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static MultipartFormDataContent CreateUploadContent()
    {
        const string csv =
            "reference,amount,status,date\n" +
            "HARD-CASE-7,350.00,Completed,2026-03-20";

        return CreateUploadContent(csv);
    }

    private sealed class InMemoryPaymentReconciliationStatePort : IPaymentReconciliationStatePort
    {
        public Task<bool> TryResolveUnknownPaymentAsync(
            Guid paymentId,
            Guid reconciliationRunId,
            ReconciliationPaymentStatus resolvedStatus,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }

    private static MultipartFormDataContent CreateUploadContent(string csv)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(BillerId.ToString()), "billerId");
        content.Add(new StringContent("2026-03-20"), "settlementDate");
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "settlement.csv");
        return content;
    }

    private sealed class FailedPaymentReconciliationPort : IPaymentReconciliationPort
    {
        public ReconciliationPaymentStatus Status { get; } = ReconciliationPaymentStatus.Failed;
        public decimal WalletBalance { get; } = 500m;
        public int LedgerEntryCount { get; } = 3;

        public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
            Guid billerId,
            DateOnly settlementDate,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ReconcilablePayment> payments =
            [
                new(
                    PaymentId,
                    AccountId,
                    "HARD-CASE-7",
                    Money.Of(350m),
                    Status)
            ];
            return Task.FromResult(payments);
        }
    }

    private sealed class UnknownPaymentReconciliationPort : IPaymentReconciliationPort, IPaymentReconciliationStatePort
    {
        private readonly Dictionary<string, ReconcilablePayment> _payments = new(StringComparer.Ordinal)
        {
            ["LISTED-UNKNOWN"] = new(
                Guid.NewGuid(), AccountId, "LISTED-UNKNOWN", Money.Of(350m), ReconciliationPaymentStatus.Unknown),
            ["ABSENT-UNKNOWN"] = new(
                Guid.NewGuid(), AccountId, "ABSENT-UNKNOWN", Money.Of(120m), ReconciliationPaymentStatus.Unknown)
        };

        public ReconciliationPaymentStatus GetStatus(string reference) => _payments[reference].Status;

        public Task<IReadOnlyList<ReconcilablePayment>> GetPaymentsForReconciliationAsync(
            Guid billerId,
            DateOnly settlementDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReconcilablePayment>>(_payments.Values.ToArray());

        public Task<bool> TryResolveUnknownPaymentAsync(
            Guid paymentId,
            Guid reconciliationRunId,
            ReconciliationPaymentStatus resolvedStatus,
            CancellationToken cancellationToken = default)
        {
            string? reference = _payments
                .FirstOrDefault(pair => pair.Value.PaymentId == paymentId)
                .Key;
            if (reference is null || _payments[reference].Status != ReconciliationPaymentStatus.Unknown)
            {
                return Task.FromResult(false);
            }

            _payments[reference] = _payments[reference] with { Status = resolvedStatus };
            return Task.FromResult(true);
        }
    }
}