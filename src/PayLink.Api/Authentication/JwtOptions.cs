using System.Text;

namespace PayLink.Api.Authentication;

public sealed class JwtOptions
{
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public int AccessTokenMinutes { get; init; } = 15;
    private const string PlaceholderMarker = "change_me";

    public void Validate(bool allowPlaceholderKey = false)
    {
        if (string.IsNullOrWhiteSpace(Issuer))
            throw new InvalidOperationException("Jwt:Issuer must be configured.");

        if (string.IsNullOrWhiteSpace(Audience))
            throw new InvalidOperationException("Jwt:Audience must be configured.");

        if (string.IsNullOrWhiteSpace(Key) || Encoding.UTF8.GetByteCount(Key) < MinimumKeyBytes)
            throw new InvalidOperationException(
                $"Jwt:Key must be configured with at least {MinimumKeyBytes} bytes.");

        if (AccessTokenMinutes <= 0)
            throw new InvalidOperationException("Jwt:AccessTokenMinutes must be greater than zero.");
        
        if (!allowPlaceholderKey &&                            
        Key.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException(
            "Jwt:Key is still the placeholder value. Set a real secret (JWT_KEY) outside Development.");
    }
}