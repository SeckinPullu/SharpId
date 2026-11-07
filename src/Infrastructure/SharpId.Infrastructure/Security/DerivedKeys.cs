using System.Security.Cryptography;

namespace SharpId.Infrastructure.Security;

/// <summary>Keys derived from one master secret; changing the derivation makes stored data unreadable.</summary>
internal sealed class DerivedKeys
{
    public const int IdSize = 4;
    private const int KeySize = 32;

    private static readonly byte[] Salt = "SharpId"u8.ToArray();
    private static readonly byte[] IdInfo = "SharpId key id v1"u8.ToArray();
    private static readonly byte[] EncryptionInfo = "SharpId field encryption v1"u8.ToArray();
    private static readonly byte[] BlindIndexInfo = "SharpId blind index v1"u8.ToArray();

    private readonly byte[] _id;
    private readonly byte[] _encryptionKey;
    private readonly byte[] _blindIndexKey;

    private DerivedKeys(byte[] id, byte[] encryptionKey, byte[] blindIndexKey)
    {
        _id = id;
        _encryptionKey = encryptionKey;
        _blindIndexKey = blindIndexKey;
    }

    public ReadOnlySpan<byte> Id => _id;

    public ReadOnlySpan<byte> EncryptionKey => _encryptionKey;

    public ReadOnlySpan<byte> BlindIndexKey => _blindIndexKey;

    public static DerivedKeys From(string masterSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(masterSecret);
        var secret = StrictText.Encode(masterSecret);

        return new DerivedKeys(
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, IdSize, Salt, IdInfo),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, KeySize, Salt, EncryptionInfo),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, KeySize, Salt, BlindIndexInfo));
    }
}
