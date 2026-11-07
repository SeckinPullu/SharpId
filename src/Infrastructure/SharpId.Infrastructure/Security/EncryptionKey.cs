using System.Security.Cryptography;
using System.Text;

namespace SharpId.Infrastructure.Security;

/// <summary>Keys derived from one master secret; changing the derivation makes stored data unreadable.</summary>
internal sealed class EncryptionKey
{
    public const int IdSize = 4;
    private const int KeySize = 32;

    private static readonly byte[] Salt = "SharpId"u8.ToArray();
    private static readonly byte[] IdInfo = "SharpId key id v1"u8.ToArray();
    private static readonly byte[] EncryptionInfo = "SharpId field encryption v1"u8.ToArray();
    private static readonly byte[] BlindIndexInfo = "SharpId blind index v1"u8.ToArray();

    private EncryptionKey(byte[] id, byte[] encryptionKey, byte[] blindIndexKey)
    {
        Id = id;
        EncryptionKeyBytes = encryptionKey;
        BlindIndexKeyBytes = blindIndexKey;
    }

    public byte[] Id { get; }

    public byte[] EncryptionKeyBytes { get; }

    public byte[] BlindIndexKeyBytes { get; }

    public static EncryptionKey Derive(string masterSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(masterSecret);
        var secret = Encoding.UTF8.GetBytes(masterSecret);

        return new EncryptionKey(
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, IdSize, Salt, IdInfo),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, KeySize, Salt, EncryptionInfo),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, KeySize, Salt, BlindIndexInfo));
    }
}
