using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using PayLink.Accounts;
using PayLink.Api.Controllers;
using PayLink.BillerIntegration;
using PayLink.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.Infrastructure.Repositories;
using PayLink.Payments;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Events;

namespace PayLink.Api.IntegrationTests;

[Collection("PaymentApiIntegration")]
public sealed class PaymentsApiIntegrationTests(PaymentApiIntegrationFixture fixture)
{
    private const string ElectroCoServiceId = "f0000000-0000-0000-0000-000000000001";
    private const string InactiveAquaCoServiceId = "f0000000-0000-0000-0000-000000000002";

    private static Dictionary<string, string?> Configuration(string connectionString) => new()
    {
        ["ConnectionStrings:PayLink"] = connectionString
    };

    private WebApplicationFactory<Program> CreateFactory(
        Guid accountId,
        ControllableBillerAdapter? electroAdapter = null,
        TimeSpan? billerTimeout = null,
        bool authenticate = true,
        IBillerCatalog? catalog = null)
    {
        electroAdapter ??= new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-API-1",
            billerCode: "ELECTROCO");

        return ApiTestHost.CreateFactory(
            authenticate: authenticate,
            role: authenticate ? "Customer" : null,
            accountId: authenticate ? accountId : null,
            configuration: Configuration(fixture.ConnectionString),
            configureServices: services =>
            {
                services.RemoveAll<IBillerAdapter>();
                services.AddSingleton<IBillerAdapter>(electroAdapter);
                services.AddSingleton<IBillerAdapter>(new ControllableBillerAdapter(
                    BillerPaymentStatus.Succeeded,
                    reference: "REF-AQUA-API-1",
                    billerCode: "AQUACO"));

                if (catalog is not null)
                {
                    services.RemoveAll<IBillerCatalog>();
                    services.AddSingleton(catalog);
                }

                if (billerTimeout is not null)
                {
                    services.RemoveAll<PaymentProcessingOptions>();
                    services.AddSingleton(new PaymentProcessingOptions
                    {
                        BillerTimeout = billerTimeout.Value
                    });
                }
            });
    }

    private static object ValidRequest(
        string idempotencyKey,
        decimal amount = 100m,
        string serviceId = ElectroCoServiceId,
        Dictionary<string, string>? fields = null) =>
        new
        {
            billerServiceId = Guid.Parse(serviceId),
            amount,
            idempotencyKey,
            fields = fields ?? new Dictionary<string, string> { ["meterNumber"] = "12345" }
        };

    [Fact]
    public async Task InitiatePayment_ValidRequest_ReturnsCreatedAndCompletesPayment()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-API-OK-1",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-api-valid-1"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        PaymentStatusResponse? body = await response.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        Assert.NotNull(body);
        Assert.Equal("Completed", body.Status);
        Assert.Equal(100m, body.Amount);
        Assert.Equal(2.5m, body.FeeAmount);
        Assert.Equal(102.5m, body.TotalAmount);
        Assert.Equal($"/api/v1/payments/{body.PaymentId}", response.Headers.Location?.AbsolutePath);
        Assert.Equal(1, adapter.PayCalls);

        await using PayLinkDbContext db = fixture.CreateDbContext();
        Payment stored = await db.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == body.PaymentId);
        Assert.Equal(PaymentStatus.Completed, stored.Status);
        Assert.Equal(customer.AccountId, stored.AccountId);
        PaymentIdempotency idempotency = await db.Set<PaymentIdempotency>()
            .AsNoTracking()
            .SingleAsync(x => x.AccountId == customer.AccountId && x.Key == "idem-api-valid-1");
        Assert.Equal(PaymentIdempotencyStatus.Completed, idempotency.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(1.001)]
    [InlineData(4.99)]
    public async Task InitiatePayment_InvalidAmount_ReturnsBadRequest(decimal amount)
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest($"idem-invalid-amount-{amount}", amount));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task InitiatePayment_MissingRequiredBillerFields_ReturnsBadRequest()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-NOT-CALLED",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();

        object request = new
        {
            billerServiceId = Guid.Parse(ElectroCoServiceId),
            amount = 100m,
            idempotencyKey = "idem-missing-fields-1"
        };

        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/payments", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("meterNumber", body);
        Assert.Equal(0, adapter.PayCalls);
    }

    [Fact]
    public async Task InitiatePayment_UnknownBillerService_ReturnsBadRequest()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-unknown-service-1", serviceId: Guid.NewGuid().ToString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task InitiatePayment_InactiveBillerService_ReturnsBadRequest()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(
            customer.AccountId,
            catalog: PaymentIntegrationFakes.CatalogFor(
                Guid.Parse(InactiveAquaCoServiceId),
                billerCode: "AQUACO",
                serviceCode: "WATER",
                isActive: false));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest(
                "idem-inactive-service-1",
                serviceId: InactiveAquaCoServiceId,
                fields: new Dictionary<string, string> { ["customerNumber"] = "555" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task InitiatePayment_InsufficientWalletBalance_RecordsRejectedPayment()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(50m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-NOT-CALLED",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-insufficient-1"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        PaymentStatusResponse? body = await response.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        Assert.NotNull(body);
        Assert.Equal("Rejected", body.Status);
        Assert.Contains("insufficient funds", body.FailureReason);
        Assert.Equal(0, adapter.PayCalls);

        await using PayLinkDbContext db = fixture.CreateDbContext();
        Payment stored = await db.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == body.PaymentId);
        Assert.Equal(PaymentStatus.Rejected, stored.Status);
    }

    [Fact]
    public async Task InitiatePayment_DuplicateIdempotencyKeyWithSameRequest_ReplaysOriginalPayment()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-DUP-1",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();
        object request = ValidRequest("idem-duplicate-same-1");

        using HttpResponseMessage first = await client.PostAsJsonAsync("/api/v1/payments", request);
        using HttpResponseMessage second = await client.PostAsJsonAsync("/api/v1/payments", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        PaymentStatusResponse? firstBody = await first.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        PaymentStatusResponse? secondBody = await second.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        Assert.NotNull(firstBody);
        Assert.NotNull(secondBody);
        Assert.Equal(firstBody.PaymentId, secondBody.PaymentId);
        Assert.Equal("Completed", secondBody.Status);
        Assert.Equal(1, adapter.PayCalls);

        await using PayLinkDbContext db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Set<Payment>().CountAsync(p => p.AccountId == customer.AccountId));
    }

    [Fact]
    public async Task InitiatePayment_DuplicateIdempotencyKeyWithDifferentRequest_ReturnsConflict()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-CONFLICT-1",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-conflict-1", amount: 100m));
        using HttpResponseMessage second = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-conflict-1", amount: 200m));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        using JsonDocument document = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(409, document.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Idempotency conflict", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(1, adapter.PayCalls);
    }

    [Fact]
    public async Task InitiatePayment_ConfirmedBillerRefusal_ReturnsRefundedPayment()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Refused,
            reason: "Invalid meter details",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, adapter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-refused-1"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        PaymentStatusResponse? body = await response.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        Assert.NotNull(body);
        Assert.Equal("Refunded", body.Status);
        Assert.Equal("Invalid meter details", body.FailureReason);
        Assert.Equal(1, adapter.PayCalls);

        await using PayLinkDbContext db = fixture.CreateDbContext();
        Payment stored = await db.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == body.PaymentId);
        Assert.Equal(PaymentStatus.Refunded, stored.Status);
    }

    [Fact]
    public async Task InitiatePayment_BillerTimeout_ReturnsUnknownPaymentAndKeepsHold()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            delay: TimeSpan.FromSeconds(1),
            reference: "REF-TOO-LATE",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> factory = CreateFactory(
            customer.AccountId,
            adapter,
            billerTimeout: TimeSpan.FromMilliseconds(250));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-timeout-api-1"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        PaymentStatusResponse? body = await response.Content.ReadFromJsonAsync<PaymentStatusResponse>();
        Assert.NotNull(body);
        Assert.Equal("Unknown", body.Status);
        Assert.Null(body.FailureReason);
        Assert.Equal(1, adapter.PayCalls);

        await using PayLinkDbContext db = fixture.CreateDbContext();
        Payment stored = await db.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == body.PaymentId);
        Assert.Equal(PaymentStatus.Unknown, stored.Status);
    }

    [Fact]
    public async Task GetPayment_ExistingPayment_ReturnsSafeStatusResponse()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-get-1"));
        PaymentStatusResponse createdBody = (await created.Content.ReadFromJsonAsync<PaymentStatusResponse>())!;

        using HttpResponseMessage response = await client.GetAsync($"/api/v1/payments/{createdBody.PaymentId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal(createdBody.PaymentId, root.GetProperty("paymentId").GetGuid());
        Assert.Equal("Completed", root.GetProperty("status").GetString());
        Assert.Equal(100m, root.GetProperty("amount").GetDecimal());
        Assert.Equal(2.5m, root.GetProperty("feeAmount").GetDecimal());
        Assert.Equal(102.5m, root.GetProperty("totalAmount").GetDecimal());
        Assert.DoesNotContain("recovery", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lease", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("claim", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetPayment_NonexistentPayment_ReturnsNotFound()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/api/v1/payments/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetPayment_AnotherCustomersPayment_ReturnsForbiddenWithoutLeakingDetails()
    {
        SeededCustomer owner = await fixture.SeedFundedCustomerWalletAsync(500m);
        SeededCustomer other = await fixture.SeedFundedCustomerWalletAsync(500m);
        var adapter = new ControllableBillerAdapter(
            BillerPaymentStatus.Succeeded,
            reference: "REF-OWNER-1",
            billerCode: "ELECTROCO");
        using WebApplicationFactory<Program> ownerFactory = CreateFactory(owner.AccountId, adapter);
        using HttpClient ownerClient = ownerFactory.CreateClient();

        using HttpResponseMessage created = await ownerClient.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-owner-1"));
        PaymentStatusResponse createdBody = (await created.Content.ReadFromJsonAsync<PaymentStatusResponse>())!;

        using WebApplicationFactory<Program> otherFactory = CreateFactory(other.AccountId);
        using HttpClient otherClient = otherFactory.CreateClient();
        using HttpResponseMessage response = await otherClient.GetAsync($"/api/v1/payments/{createdBody.PaymentId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        string json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("REF-OWNER-1", json);
        Assert.DoesNotContain(createdBody.PaymentId.ToString(), json);
    }

    [Fact]
    public async Task PaymentsEndpoints_WithoutAuthentication_ReturnUnauthorized()
    {
        SeededCustomer customer = await fixture.SeedFundedCustomerWalletAsync(500m);
        using WebApplicationFactory<Program> factory = CreateFactory(customer.AccountId, authenticate: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage post = await client.PostAsJsonAsync(
            "/api/v1/payments",
            ValidRequest("idem-unauth-1"));
        using HttpResponseMessage get = await client.GetAsync($"/api/v1/payments/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
    }

    [Fact]
    public void DependencyInjection_RealApplicationContainer_ResolvesPaymentsAndAdapters()
    {
        using WebApplicationFactory<Program> factory = ApiTestHost.CreateFactory(
            configuration: Configuration(fixture.ConnectionString));
        using IServiceScope scope = factory.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;

        Assert.NotNull(services.GetRequiredService<PaymentOrchestrator>());
        Assert.NotNull(services.GetRequiredService<PaymentIdempotencyService>());
        Assert.NotNull(services.GetRequiredService<IPaymentIdempotencyStore>());
        Assert.NotNull(services.GetRequiredService<IBillerCatalog>());
        Assert.NotNull(services.GetRequiredService<IFraudAssessment>());
        Assert.NotNull(services.GetRequiredService<IWalletOperations>());
        Assert.NotNull(services.GetRequiredService<IWalletLocator>());
        Assert.NotNull(services.GetRequiredService<IFeeCalculation>());
        Assert.NotNull(services.GetRequiredService<IPaymentStore>());
        Assert.NotNull(services.GetRequiredService<IPaymentQuery>());
        Assert.NotNull(services.GetRequiredService<PaymentProcessingOptions>());
        Assert.NotNull(services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PaymentOrchestrator>>());
        Assert.NotNull(services.GetRequiredService<IEventPublisher>());

        IBillerAdapterFactory adapterFactory = services.GetRequiredService<IBillerAdapterFactory>();
        Assert.IsType<ElectroCoAdapter>(adapterFactory.Create("ELECTROCO"));
        Assert.IsType<AquaCoAdapter>(adapterFactory.Create("AQUACO"));
    }
}