using System.Net.Http.Json;

namespace PayLink.Api.IntegrationTests;

internal static class ApiRequests
{
    public static async Task<HttpResponseMessage> SendAsync(
        string? role, HttpMethod method, string url,
        object? body = null, string? idempotencyKey = null, Guid? accountId = null)
    {
        using var factory = ApiTestHost.CreateFactory(
            authenticate: role is not null,
            role: role,
            accountId: accountId);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(method, url);

        if (body is not null) request.Content = JsonContent.Create(body);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);

        return await client.SendAsync(request);
    }
}