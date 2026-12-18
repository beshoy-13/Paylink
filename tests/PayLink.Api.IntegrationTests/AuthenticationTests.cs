using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

using PayLink.Infrastructure.Persistence;

namespace PayLink.Api.IntegrationTests;

[Collection(AuthenticationCollection.Name)]
public sealed class AuthenticationTests(AuthenticationFixture fixture)
{
    private const string Password = "Passw0rd!";

    [Fact]
    public async Task Register_ThenLogin_ReturnsTokenThatWorksOnOwnAccount()
    {
        using var client = fixture.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        var account = await RegisterAsync(client, $"  {email.ToUpperInvariant()}  ");
        var id = account.GetProperty("id").GetGuid();

        var token = await LoginAsync(client, email, Password);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/accounts/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(id, JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Login_WrongPasswordAndUnknownEmail_ReturnSameUnauthorizedResponse()
    {
        using var client = fixture.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        await RegisterAsync(client, email);

        using var wrongPassword = await PostLoginAsync(client, email, "not-the-password");
        using var unknownEmail = await PostLoginAsync(client, $"{Guid.NewGuid():N}@example.com", Password);

        var wrongPasswordBody = await wrongPassword.Content.ReadAsStringAsync();
        var unknownEmailBody = await unknownEmail.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknownEmail.StatusCode);
        Assert.Equal(wrongPasswordBody, unknownEmailBody);
        Assert.Contains("auth.invalid_credentials", wrongPasswordBody);
        Assert.DoesNotContain(email, unknownEmailBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_BlockedAccount_ReturnsForbidden()
    {
        using var client = fixture.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        var account = await RegisterAsync(client, email);
        await fixture.BlockAccountAsync(account.GetProperty("id").GetGuid());

        using var response = await PostLoginAsync(client, email, Password);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("account.blocked", body);
    }

    [Fact]
    public async Task ProtectedEndpoint_ExpiredWrongSignatureOrMissingToken_ReturnsUnauthorized()
    {
        using var client = fixture.CreateClient();
        var accountId = Guid.NewGuid();

        var expired = MakeToken(accountId, ApiTestHost.TestJwtKey, DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(-5));
        var wrongSignature = MakeToken(accountId, new string('x', 40), DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(15));

        using var expiredResponse = await GetWithTokenAsync(client, accountId, expired);
        using var wrongSignatureResponse = await GetWithTokenAsync(client, accountId, wrongSignature);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSignatureResponse.StatusCode);

        using var noToken = await client.GetAsync($"/api/v1/accounts/{accountId}");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
    }

    [Fact]
    public async Task CustomerToken_OnAdminEndpoint_ReturnsForbidden()
    {
        using var client = fixture.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        await RegisterAsync(client, email);
        var token = await LoginAsync(client, email, Password);
        var accountId = Guid.NewGuid();

        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/accounts/{accountId}/verification");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Login_ExceedingPerIpRateLimit_ReturnsTooManyRequests()
    {
        using var factory = ApiTestHost.CreateFactory(
            authenticate: false,
            loginPermitLimit: 2,
            configure: services =>
            {
                var old = services.Single(s => s.ServiceType == typeof(DbContextOptions<PayLinkDbContext>));
                services.Remove(old);
                services.AddDbContext<PayLinkDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
            });
        using var client = factory.CreateClient();

        using var first = await PostLoginAsync(client, $"{Guid.NewGuid():N}@example.com", Password);
        using var second = await PostLoginAsync(client, $"{Guid.NewGuid():N}@example.com", Password);
        using var third = await PostLoginAsync(client, $"{Guid.NewGuid():N}@example.com", Password);

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    private static async Task<JsonElement> RegisterAsync(HttpClient client, string email)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/accounts", new
        {
            fullName = "Test User",
            email,
            phoneNumber = $"+2010{Random.Shared.Next(10000000, 99999999)}",
            password = Password,
            role = "Customer"
        });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

    private static async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        using var response = await PostLoginAsync(client, email, password);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Bearer", json.GetProperty("tokenType").GetString());
        Assert.True(json.GetProperty("expiresAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        return json.GetProperty("accessToken").GetString()!;
    }

    private static async Task<HttpResponseMessage> GetWithTokenAsync(HttpClient client, Guid accountId, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/accounts/{accountId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static string MakeToken(Guid accountId, string key, DateTime notBefore, DateTime expires)
    {
        var token = new JwtSecurityToken(
            issuer: ApiTestHost.TestJwtIssuer,
            audience: ApiTestHost.TestJwtAudience,
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, accountId.ToString()),
                new Claim(ClaimTypes.Role, "Customer")
            ],
            notBefore: notBefore,
            expires: expires,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
