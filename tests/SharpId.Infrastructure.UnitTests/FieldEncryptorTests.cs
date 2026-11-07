using System.Security.Cryptography;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class FieldEncryptorTests
{
    private const string Secret = "unit-test-master-secret-0123456789abcdef";
    private const string Context = "User.Email";

    private readonly AesGcmFieldEncryptor _encryptor = new(EncryptionKey.Derive(Secret));

    [Theory]
    [InlineData("")]
    [InlineData("ada@example.com")]
    [InlineData("Çağrı Öztürk 🙂")]
    public void Decrypt_returns_the_encrypted_value(string plaintext) =>
        Assert.Equal(plaintext, _encryptor.Decrypt(_encryptor.Encrypt(plaintext, Context), Context));

    [Fact]
    public void Decrypt_handles_long_values()
    {
        var plaintext = new string('x', 100_000);

        Assert.Equal(plaintext, _encryptor.Decrypt(_encryptor.Encrypt(plaintext, Context), Context));
    }

    [Fact]
    public void Encrypting_the_same_value_twice_gives_different_ciphertexts() =>
        Assert.NotEqual(_encryptor.Encrypt("ada@example.com", Context), _encryptor.Encrypt("ada@example.com", Context));

    [Fact]
    public void Changing_any_byte_of_the_ciphertext_fails_decryption()
    {
        var ciphertext = Convert.FromBase64String(_encryptor.Encrypt("ada@example.com", Context));

        for (var index = 0; index < ciphertext.Length; index++)
        {
            var tampered = (byte[])ciphertext.Clone();
            tampered[index] ^= 0x01;

            Assert.ThrowsAny<CryptographicException>(() => _encryptor.Decrypt(Convert.ToBase64String(tampered), Context));
        }
    }

    [Fact]
    public void Decrypting_under_another_context_fails() =>
        Assert.ThrowsAny<CryptographicException>(
            () => _encryptor.Decrypt(_encryptor.Encrypt("ada@example.com", "User.Email"), "User.Phone"));

    [Fact]
    public void Decrypting_with_another_secret_fails()
    {
        var other = new AesGcmFieldEncryptor(EncryptionKey.Derive("another-master-secret-0123456789abcdef"));

        var exception = Assert.ThrowsAny<CryptographicException>(
            () => other.Decrypt(_encryptor.Encrypt("ada@example.com", Context), Context));
        Assert.Contains("unknown key", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("AQ==")]
    [InlineData("")]
    public void Decrypting_a_malformed_value_fails(string ciphertext) =>
        Assert.ThrowsAny<CryptographicException>(() => _encryptor.Decrypt(ciphertext, Context));

    [Fact]
    public void Ciphertext_starts_with_the_format_and_key_id()
    {
        var key = EncryptionKey.Derive(Secret);
        var ciphertext = Convert.FromBase64String(_encryptor.Encrypt("ada@example.com", Context));

        Assert.Equal(1, ciphertext[0]);
        Assert.Equal(key.Id, ciphertext[1..(1 + EncryptionKey.IdSize)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_context_is_required(string? context)
    {
        Assert.ThrowsAny<ArgumentException>(() => _encryptor.Encrypt("value", context!));
        Assert.ThrowsAny<ArgumentException>(() => _encryptor.Decrypt("value", context!));
    }
}
