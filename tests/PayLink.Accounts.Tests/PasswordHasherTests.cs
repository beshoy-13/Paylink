using System.Security.Cryptography;

using PayLink.Accounts;

namespace PayLink.Accounts.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void HashPassword_UsesCurrentIterationCount()
    {
        var stored = PasswordHasher.HashPassword("Passw0rd!");

        Assert.StartsWith($"{PasswordHasher.CurrentIterations}.", stored);
    }

    [Fact]
    public void Verify_CorrectPassword_ReturnsTrue()
    {
        var stored = PasswordHasher.HashPassword("Passw0rd!");

        Assert.True(PasswordHasher.Verify("Passw0rd!", stored));
    }

    [Fact]
    public void Verify_WrongPassword_ReturnsFalse()
    {
        var stored = PasswordHasher.HashPassword("Passw0rd!");

        Assert.False(PasswordHasher.Verify("wrong-password", stored));
    }

    [Fact]
    public void Verify_HashFromOlderIterationCount_ReturnsTrue()
    {
        const int oldIterations = 1_000;
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            "Passw0rd!", salt, oldIterations, HashAlgorithmName.SHA256, 32);
        var stored = $"{oldIterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";

        Assert.True(PasswordHasher.Verify("Passw0rd!", stored));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("600000.only-salt")]
    [InlineData("600000.!!!!.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("not-a-number.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("999999999999999999999999.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Verify_MalformedHash_ReturnsFalseWithoutThrowing(string stored)
    {
        Assert.False(PasswordHasher.Verify("Passw0rd!", stored));
    }

    [Fact]
    public void NeedsRehash_OnlyTrueForOlderIterationCounts()
    {
        var current = PasswordHasher.HashPassword("Passw0rd!");

        Assert.True(PasswordHasher.NeedsRehash(
            "1000.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="));
        Assert.False(PasswordHasher.NeedsRehash(current));
        Assert.False(PasswordHasher.NeedsRehash("malformed-hash"));
    }
}
