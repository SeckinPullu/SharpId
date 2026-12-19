using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class BlindIndexerTests
{
    private readonly HmacBlindIndexer _indexer = new(DerivedKeys.From(TestSecrets.Primary));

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
        var other = new HmacBlindIndexer(DerivedKeys.From(TestSecrets.Other));

        Assert.NotEqual(_indexer.Compute("ada@example.com", "User.Email"), other.Compute("ada@example.com", "User.Email"));
    }

    [Fact]
    public void All_indexes_hold_one_per_configured_key_with_the_current_key_first()
    {
        var ring = new HmacBlindIndexer(DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other, TestSecrets.Third]));

        Assert.Equal(
            [
                _indexer.Compute("ada@example.com", "User.Email"),
                new HmacBlindIndexer(DerivedKeys.From(TestSecrets.Other)).Compute("ada@example.com", "User.Email"),
                new HmacBlindIndexer(DerivedKeys.From(TestSecrets.Third)).Compute("ada@example.com", "User.Email"),
            ],
            ring.ComputeAll("ada@example.com", "User.Email"));
    }

    [Fact]
    public void Writes_index_with_the_current_key_only() =>
        Assert.Equal(
            _indexer.Compute("ada@example.com", "User.Email"),
            new HmacBlindIndexer(DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other])).Compute("ada@example.com", "User.Email"));

    [Fact]
    public void Without_previous_secrets_all_indexes_are_the_current_one() =>
        Assert.Equal([_indexer.Compute("ada@example.com", "User.Email")], _indexer.ComputeAll("ada@example.com", "User.Email"));

    [Fact]
    public void The_index_is_a_base64_sha256_mac() =>
        Assert.Equal(32, Convert.FromBase64String(_indexer.Compute("ada@example.com", "User.Email")).Length);

    [Fact]
    public void Invalid_unicode_is_rejected_rather_than_collapsed()
    {
        // Built in code because attribute arguments cannot carry a lone surrogate.
        Assert.ThrowsAny<ArgumentException>(() => _indexer.Compute("a" + (char)0xD800, "User.Email"));
        Assert.ThrowsAny<ArgumentException>(() => _indexer.Compute("a" + (char)0xDBFF, "User.Email"));
    }

    [Fact]
    public void A_context_with_a_null_character_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => _indexer.Compute("value", "User\0Email"));
        Assert.Throws<ArgumentException>(() => _indexer.ComputeAll("value", "User\0Email"));
    }
}
