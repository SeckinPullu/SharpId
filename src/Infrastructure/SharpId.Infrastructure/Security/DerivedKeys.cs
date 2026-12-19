using System.Security.Cryptography;

namespace SharpId.Infrastructure.Security;

/// <summary>The keys derived from the master secret and every previous secret; changing the derivation makes stored data unreadable.</summary>
internal sealed class DerivedKeys
{
    public const int IdSize = 4;
    private const int KeySize = 32;

    private static readonly byte[] Salt = "SharpId"u8.ToArray();
    private static readonly byte[] IdInfo = "SharpId key id v1"u8.ToArray();
    private static readonly byte[] EncryptionInfo = "SharpId field encryption v1"u8.ToArray();
    private static readonly byte[] BlindIndexInfo = "SharpId blind index v1"u8.ToArray();

    private DerivedKeys(IReadOnlyList<Key> all)
    {
        All = all;
    }

    /// <summary>The master secret's keys, which encrypt and index every write.</summary>
    public Key Current => All[0];

    /// <summary>Every configured secret's keys, the current ones first.</summary>
    public IReadOnlyList<Key> All { get; }

    /// <summary>True while previous secrets are configured, so lookups and decryption still accept their keys.</summary>
    public bool HasPrevious => All.Count > 1;

    public static DerivedKeys From(string masterSecret, IEnumerable<string>? previousSecrets = null)
    {
        var all = new List<Key> { Key.From(masterSecret) };

        foreach (var secret in previousSecrets ?? [])
        {
            var key = Key.From(secret);

            // Options validation reports this with a clear message first; a ring with two equal ids could pick the wrong key.
            if (all.Any(existing => existing.HexId == key.HexId))
            {
                throw new ArgumentException("Two configured secrets derive the same key id.", nameof(previousSecrets));
            }

            all.Add(key);
        }

        return new DerivedKeys(all);
    }

    /// <summary>The configured key with this id, or null when no configured secret derives it.</summary>
    public Key? Find(ReadOnlySpan<byte> id)
    {
        foreach (var key in All)
        {
            if (id.SequenceEqual(key.Id))
            {
                return key;
            }
        }

        return null;
    }

    /// <summary>The key id derived from a secret, as lowercase hex.</summary>
    public static string HexIdOf(string secret) => Key.From(secret).HexId;

    /// <summary>The keys derived from one secret.</summary>
    internal sealed class Key
    {
        private readonly byte[] _id;
        private readonly byte[] _encryptionKey;
        private readonly byte[] _blindIndexKey;

        private Key(byte[] id, byte[] encryptionKey, byte[] blindIndexKey)
        {
            _id = id;
            _encryptionKey = encryptionKey;
            _blindIndexKey = blindIndexKey;
            HexId = Convert.ToHexStringLower(id);
        }

        public ReadOnlySpan<byte> Id => _id;

        /// <summary>The key id as lowercase hex, safe to log.</summary>
        public string HexId { get; }

        public ReadOnlySpan<byte> EncryptionKey => _encryptionKey;

        public ReadOnlySpan<byte> BlindIndexKey => _blindIndexKey;

        public static Key From(string secret)
        {
            ArgumentException.ThrowIfNullOrEmpty(secret);
            var bytes = StrictText.Encode(secret);

            return new Key(
                HKDF.DeriveKey(HashAlgorithmName.SHA256, bytes, IdSize, Salt, IdInfo),
                HKDF.DeriveKey(HashAlgorithmName.SHA256, bytes, KeySize, Salt, EncryptionInfo),
                HKDF.DeriveKey(HashAlgorithmName.SHA256, bytes, KeySize, Salt, BlindIndexInfo));
        }
    }
}
