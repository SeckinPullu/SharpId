using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>AES-256-GCM over <c>format | key id | nonce | ciphertext | tag</c>, with the header and context authenticated.</summary>
internal sealed class AesGcmFieldEncryptor(EncryptionKey key) : IFieldEncryptor
{
    private const byte FormatVersion = 1;
    private const int HeaderSize = 1 + EncryptionKey.IdSize;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Overhead = HeaderSize + NonceSize + TagSize;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Encrypt(string plaintext, string context)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentException.ThrowIfNullOrEmpty(context);

        var plain = StrictUtf8.GetBytes(plaintext);
        var output = new byte[Overhead + plain.Length];
        output[0] = FormatVersion;
        key.Id.CopyTo(output, 1);
        RandomNumberGenerator.Fill(output.AsSpan(HeaderSize, NonceSize));

        using var aes = new AesGcm(key.EncryptionKeyBytes, TagSize);
        aes.Encrypt(
            output.AsSpan(HeaderSize, NonceSize),
            plain,
            output.AsSpan(HeaderSize + NonceSize, plain.Length),
            output.AsSpan(output.Length - TagSize),
            AssociatedData(output.AsSpan(0, HeaderSize), context));

        return Convert.ToBase64String(output);
    }

    public string Decrypt(string ciphertext, string context)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        ArgumentException.ThrowIfNullOrEmpty(context);

        var data = FromBase64(ciphertext);

        if (data.Length < Overhead || data[0] != FormatVersion)
        {
            throw new CryptographicException("The value is not in a supported ciphertext format.");
        }

        if (!data.AsSpan(1, EncryptionKey.IdSize).SequenceEqual(key.Id))
        {
            throw new CryptographicException("The value was encrypted with an unknown key.");
        }

        var plain = new byte[data.Length - Overhead];

        using var aes = new AesGcm(key.EncryptionKeyBytes, TagSize);
        aes.Decrypt(
            data.AsSpan(HeaderSize, NonceSize),
            data.AsSpan(HeaderSize + NonceSize, plain.Length),
            data.AsSpan(data.Length - TagSize),
            plain,
            AssociatedData(data.AsSpan(0, HeaderSize), context));

        return StrictUtf8.GetString(plain);
    }

    private static byte[] AssociatedData(ReadOnlySpan<byte> header, string context)
    {
        var contextBytes = StrictUtf8.GetBytes(context);
        var associatedData = new byte[header.Length + contextBytes.Length];
        header.CopyTo(associatedData);
        contextBytes.CopyTo(associatedData, header.Length);

        return associatedData;
    }

    private static byte[] FromBase64(string ciphertext)
    {
        try
        {
            return Convert.FromBase64String(ciphertext);
        }
        catch (FormatException)
        {
            throw new CryptographicException("The value is not in a supported ciphertext format.");
        }
    }
}
