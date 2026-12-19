using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

/// <summary>Pins key derivation and the ciphertext format, since any change makes stored data unreadable.</summary>
public sealed class DerivedKeysTests
{
    private const string GoldenSecret = "golden-vector-master-secret-0123456789";
    private const string GoldenKeyId = "8E36D82C";
    private const string GoldenCiphertext = "AY422Cx90E5uZP5e1zJbW9YV5FB+rbcgWGCsMs/pK7LDpVKCazk3sjRvPRDPm6NAZM8L";
    private const string GoldenBlindIndex = "v6tfW2Se/BvtfijyGCOQzdleLheY+PgNwIay+B5twPA=";
    private const string GoldenValue = "golden@example.com";
    private const string Context = "User.Email";

    [Fact]
    public void Derivation_produces_three_independent_keys()
    {
        var keys = DerivedKeys.From(GoldenSecret).Current;

        Assert.Equal(DerivedKeys.IdSize, keys.Id.Length);
        Assert.Equal(32, keys.EncryptionKey.Length);
        Assert.Equal(32, keys.BlindIndexKey.Length);
        Assert.NotEqual(keys.EncryptionKey.ToArray(), keys.BlindIndexKey.ToArray());
        Assert.NotEqual(keys.Id.ToArray(), keys.EncryptionKey[..DerivedKeys.IdSize].ToArray());
    }

    [Fact]
    public void Derivation_is_deterministic_per_secret()
    {
        Assert.Equal(DerivedKeys.From(GoldenSecret).Current.EncryptionKey.ToArray(), DerivedKeys.From(GoldenSecret).Current.EncryptionKey.ToArray());
        Assert.NotEqual(DerivedKeys.From(GoldenSecret).Current.EncryptionKey.ToArray(), DerivedKeys.From(GoldenSecret + "x").Current.EncryptionKey.ToArray());
    }

    [Fact]
    public void Key_id_matches_the_golden_vector() =>
        Assert.Equal(GoldenKeyId, Convert.ToHexString(DerivedKeys.From(GoldenSecret).Current.Id));

    [Fact]
    public void Golden_ciphertext_still_decrypts() =>
        Assert.Equal(GoldenValue, new AesGcmFieldEncryptor(DerivedKeys.From(GoldenSecret)).Decrypt(GoldenCiphertext, Context));

    [Fact]
    public void Blind_index_matches_the_golden_vector() =>
        Assert.Equal(GoldenBlindIndex, new HmacBlindIndexer(DerivedKeys.From(GoldenSecret)).Compute(GoldenValue, Context));
}
