using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

/// <summary>Pins key derivation and the ciphertext format, since any change makes stored data unreadable.</summary>
public sealed class EncryptionKeyTests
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
        var key = EncryptionKey.Derive(GoldenSecret);

        Assert.Equal(EncryptionKey.IdSize, key.Id.Length);
        Assert.Equal(32, key.EncryptionKeyBytes.Length);
        Assert.Equal(32, key.BlindIndexKeyBytes.Length);
        Assert.NotEqual(key.EncryptionKeyBytes, key.BlindIndexKeyBytes);
        Assert.NotEqual(key.Id, key.EncryptionKeyBytes[..EncryptionKey.IdSize]);
    }

    [Fact]
    public void Derivation_is_deterministic_per_secret()
    {
        Assert.Equal(EncryptionKey.Derive(GoldenSecret).EncryptionKeyBytes, EncryptionKey.Derive(GoldenSecret).EncryptionKeyBytes);
        Assert.NotEqual(
            EncryptionKey.Derive(GoldenSecret).EncryptionKeyBytes,
            EncryptionKey.Derive(GoldenSecret + "x").EncryptionKeyBytes);
    }

    [Fact]
    public void Key_id_matches_the_golden_vector() =>
        Assert.Equal(GoldenKeyId, Convert.ToHexString(EncryptionKey.Derive(GoldenSecret).Id));

    [Fact]
    public void Golden_ciphertext_still_decrypts() =>
        Assert.Equal(GoldenValue, new AesGcmFieldEncryptor(EncryptionKey.Derive(GoldenSecret)).Decrypt(GoldenCiphertext, Context));

    [Fact]
    public void Blind_index_matches_the_golden_vector() =>
        Assert.Equal(GoldenBlindIndex, new HmacBlindIndexer(EncryptionKey.Derive(GoldenSecret)).Compute(GoldenValue, Context));
}
