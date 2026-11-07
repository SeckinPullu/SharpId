using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class BlindIndexerTests
{
    private const string Secret = "unit-test-master-secret-0123456789abcdef";

    private readonly HmacBlindIndexer _indexer = new(EncryptionKey.Derive(Secret));

    [Fact]
    public void The_same_value_and_context_give_the_same_index() =>
        Assert.Equal(_indexer.Compute("ada@example.com", "User.Email"), _indexer.Compute("ada@example.com", "User.Email"));

    [Fact]
    public void Different_values_give_different_indexes() =>
        Assert.NotEqual(_indexer.Compute("ada@example.com", "User.Email"), _indexer.Compute("bob@example.com", "User.Email"));

    [Fact]
    public void Different_contexts_give_different_indexes() =>
        Assert.NotEqual(_indexer.Compute("+905551112233", "User.Email"), _indexer.Compute("+905551112233", "User.Phone"));

    [Fact]
    public void Context_and_value_boundaries_cannot_be_shifted() =>
        Assert.NotEqual(_indexer.Compute("bc", "User.a"), _indexer.Compute("c", "User.ab"));

    [Fact]
    public void Different_secrets_give_different_indexes()
    {
        var other = new HmacBlindIndexer(EncryptionKey.Derive("another-master-secret-0123456789abcdef"));

        Assert.NotEqual(_indexer.Compute("ada@example.com", "User.Email"), other.Compute("ada@example.com", "User.Email"));
    }

    [Fact]
    public void The_index_is_a_base64_sha256_mac() =>
        Assert.Equal(32, Convert.FromBase64String(_indexer.Compute("ada@example.com", "User.Email")).Length);

    [Fact]
    public void A_context_with_a_null_character_is_rejected() =>
        Assert.Throws<ArgumentException>(() => _indexer.Compute("value", "User\0Email"));
}
