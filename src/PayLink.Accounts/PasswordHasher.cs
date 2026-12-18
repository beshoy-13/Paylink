using System.Globalization;
using System.Security.Cryptography;

namespace PayLink.Accounts;

public static class PasswordHasher
{
    public const int CurrentIterations = 600_000;

    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int MaxIterations = 10_000_000;

    public static string HashPassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, CurrentIterations, HashAlgorithmName.SHA256, HashSize);

        return string.Join(
            '.',
            CurrentIterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash));
    }

    public static bool Verify(string password, string storedHash)
    {
        if (password is null || !TryParse(storedHash, out var iterations, out var salt, out var expectedHash))
            return false;

        var actualHash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    internal static bool NeedsRehash(string storedHash) =>
        TryParse(storedHash, out var iterations, out _, out _) && iterations < CurrentIterations;

    private static bool TryParse(
        string storedHash, out int iterations, out byte[] salt, out byte[] expectedHash)
    {
        iterations = 0;
        salt = [];
        expectedHash = [];

        if (string.IsNullOrWhiteSpace(storedHash))
            return false;

        var parts = storedHash.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out iterations) ||
            iterations <= 0 || iterations > MaxIterations)
            return false;

        try
        {
            salt = Convert.FromBase64String(parts[1]);
            expectedHash = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException)
        {
            salt = [];
            expectedHash = [];
            return false;
        }

        return salt.Length > 0 && expectedHash.Length > 0;
    }
}