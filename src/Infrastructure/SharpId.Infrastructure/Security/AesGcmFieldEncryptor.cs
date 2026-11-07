using System.Security.Cryptography;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>AES-256-GCM over <c>format | key id | nonce | ciphertext | tag</c>, with the header and context authenticated.</summary>
internal sealed class AesGcmFieldEncryptor(DerivedKeys keys) : IFieldEncryptor
{
    private const byte FormatVersion = 1;
    private const int HeaderSize = 1 + DerivedKeys.IdSize;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Overhead = HeaderSize + NonceSize + TagSize;
    private const string UnsupportedFormat = "The value is not in a supported ciphertext format.";

    public string Encrypt(string plaintext, string context)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var contextBytes = StrictText.EncodeContext(context);

        var plain = StrictText.Encode(plaintext);
        var output = new byte[Overhead + plain.Length];
        output[0] = FormatVersion;
        keys.Id.CopyTo(output.AsSpan(1));
        RandomNumberGenerator.Fill(output.AsSpan(HeaderSize, NonceSize));

        using var aes = new AesGcm(keys.EncryptionKey, TagSize);
        aes.Encrypt(
            output.AsSpan(HeaderSize, NonceSize),
            plain,
            output.AsSpan(HeaderSize + NonceSize, plain.Length),
            output.AsSpan(output.Length - TagSize),
            AssociatedData(output.AsSpan(0, HeaderSize), contextBytes));

        return Convert.ToBase64String(output);
    }

    public string Decrypt(string ciphertext, string context)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        var contextBytes = StrictText.EncodeContext(context);

        var data = FromBase64(ciphertext);

        if (data.Length < Overhead || data[0] != FormatVersion)
        {
            throw new CryptographicException(UnsupportedFormat);
        }

        if (!data.AsSpan(1, DerivedKeys.IdSize).SequenceEqual(keys.Id))
        {
            throw new CryptographicException("The value was encrypted with an unknown key.");
        }

        var plain = new byte[data.Length - Overhead];

        using var aes = new AesGcm(keys.EncryptionKey, TagSize);
        aes.Decrypt(
            data.AsSpan(HeaderSize, NonceSize),
            data.AsSpan(HeaderSize + NonceSize, plain.Length),
            data.AsSpan(data.Length - TagSize),
            plain,
            AssociatedData(data.AsSpan(0, HeaderSize), contextBytes));

        return StrictText.Decode(plain);
    }

    private static byte[] AssociatedData(ReadOnlySpan<byte> header, byte[] context)
    {
        var associatedData = new byte[header.Length + context.Length];
        header.CopyTo(associatedData);
        context.CopyTo(associatedData, header.Length);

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
            throw new CryptographicException(UnsupportedFormat);
        }
    }
}
