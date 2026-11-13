using System.Buffers.Binary;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class PasswordHasherTests
{
    private const string Password = "Correct-Horse-1";

    private static readonly Pbkdf2PasswordHasher Hasher = Create(PasswordHashingOptions.MinimumIterations);

    [Fact]
    public void A_hash_verifies_its_password()
    {
        var hash = Hasher.Hash(Password);

        Assert.Equal(PasswordVerification.Success, Hasher.Verify(hash, Password));
        Assert.DoesNotContain(Password, hash, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_password_fails() =>
        Assert.Equal(PasswordVerification.Failed, Hasher.Verify(Hasher.Hash(Password), "Correct-Horse-2"));

    [Fact]
    public void Equal_passwords_get_different_salts() =>
        Assert.NotEqual(Hasher.Hash(Password), Hasher.Hash(Password));

    [Fact]
    public void The_hash_records_the_configured_iterations_with_pbkdf2_sha512()
    {
        var bytes = Convert.FromBase64String(Create(250_000).Hash(Password));

        Assert.Equal(0x01, bytes[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1)));
        Assert.Equal(250_000u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(5)));
    }

    [Fact]
    public void A_hash_with_fewer_iterations_than_configured_needs_a_rehash()
    {
        var oldHash = Hasher.Hash(Password);

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, Create(250_000).Verify(oldHash, Password));
    }

    [Fact]
    public void Simulated_verification_accepts_any_password()
    {
        Hasher.SimulateVerification(Password);
        Hasher.SimulateVerification(string.Empty);
    }

    private static Pbkdf2PasswordHasher Create(int iterations) =>
        new(Options.Create(new PasswordHashingOptions { Iterations = iterations }));
}
