using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using SharpId.Application.Options;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

/// <summary>The keys of the master secret and the previous secrets, which keep old data readable during secret rotation.</summary>
public sealed class KeyRingTests
{
    private const string Context = "User.Email";
    private const string Value = "ada@example.com";

    [Fact]
    public void The_master_secret_derives_the_current_key_and_previous_secrets_follow_in_order()
    {
        var ring = DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other, TestSecrets.Third]);

        Assert.Equal(DerivedKeys.HexIdOf(TestSecrets.Primary), ring.Current.HexId);
        Assert.Equal(
            [DerivedKeys.HexIdOf(TestSecrets.Primary), DerivedKeys.HexIdOf(TestSecrets.Other), DerivedKeys.HexIdOf(TestSecrets.Third)],
            ring.All.Select(key => key.HexId));
        Assert.True(ring.HasPrevious);
        Assert.False(DerivedKeys.From(TestSecrets.Primary).HasPrevious);
    }

    [Fact]
    public void A_key_id_is_lowercase_hex_of_four_bytes()
    {
        var key = DerivedKeys.From(TestSecrets.Primary).Current;

        Assert.Equal(Convert.ToHexStringLower(key.Id), key.HexId);
        Assert.Equal(DerivedKeys.IdSize * 2, key.HexId.Length);
    }

    [Fact]
    public void Every_configured_key_decrypts_what_it_encrypted()
    {
        var ring = new AesGcmFieldEncryptor(DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other, TestSecrets.Third]));

        foreach (var secret in new[] { TestSecrets.Primary, TestSecrets.Other, TestSecrets.Third })
        {
            var ciphertext = new AesGcmFieldEncryptor(DerivedKeys.From(secret)).Encrypt(Value, Context);

            Assert.Equal(Value, ring.Decrypt(ciphertext, Context));
        }
    }

    [Fact]
    public void Encryption_always_uses_the_current_key()
    {
        var ring = DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other]);
        var ciphertext = Convert.FromBase64String(new AesGcmFieldEncryptor(ring).Encrypt(Value, Context));

        Assert.Equal(ring.Current.Id.ToArray(), ciphertext[1..(1 + DerivedKeys.IdSize)]);
        Assert.Equal(Value, new AesGcmFieldEncryptor(DerivedKeys.From(TestSecrets.Primary)).Decrypt(Convert.ToBase64String(ciphertext), Context));
    }

    [Fact]
    public void A_ciphertext_whose_key_id_names_another_configured_key_fails_the_tag_check()
    {
        var ring = DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other]);
        var encryptor = new AesGcmFieldEncryptor(ring);
        var ciphertext = Convert.FromBase64String(encryptor.Encrypt(Value, Context));
        ring.All[1].Id.CopyTo(ciphertext.AsSpan(1));

        // Both keys are known, so the key lookup passes and only the authenticated header stops the swap.
        var exception = Assert.ThrowsAny<CryptographicException>(() => encryptor.Decrypt(Convert.ToBase64String(ciphertext), Context));
        Assert.IsType<AuthenticationTagMismatchException>(exception);
    }

    [Fact]
    public void A_ciphertext_of_a_secret_no_longer_configured_names_an_unknown_key()
    {
        var old = new AesGcmFieldEncryptor(DerivedKeys.From(TestSecrets.Third)).Encrypt(Value, Context);
        var ring = new AesGcmFieldEncryptor(DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other]));

        var exception = Assert.ThrowsAny<CryptographicException>(() => ring.Decrypt(old, Context));
        Assert.Equal("The value was encrypted with an unknown key.", exception.Message);
    }

    [Fact]
    public void A_ring_refuses_two_secrets_with_the_same_key_id() =>
        Assert.Throws<ArgumentException>(() => DerivedKeys.From(TestSecrets.CollidingFirst, [TestSecrets.CollidingSecond]));

    [Fact]
    public void The_collision_secrets_really_share_a_key_id() =>
        Assert.Equal(DerivedKeys.HexIdOf(TestSecrets.CollidingFirst), DerivedKeys.HexIdOf(TestSecrets.CollidingSecond));

    [Fact]
    public void Validation_rejects_a_previous_secret_with_the_key_id_of_the_master_secret_without_echoing_it()
    {
        var result = Validate(TestSecrets.CollidingFirst, TestSecrets.Other, TestSecrets.CollidingSecond);

        Assert.True(result.Failed);
        Assert.Equal("PreviousSecrets:1 derives the same key id as MasterSecret; generate another secret.", Assert.Single(result.Failures!));
        Assert.DoesNotContain(TestSecrets.CollidingSecond, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_rejects_two_previous_secrets_with_the_same_key_id()
    {
        var result = Validate(TestSecrets.Primary, TestSecrets.CollidingFirst, TestSecrets.CollidingSecond);

        Assert.Equal("PreviousSecrets:1 derives the same key id as PreviousSecrets:0; generate another secret.", Assert.Single(result.Failures!));
    }

    [Fact]
    public void Validation_accepts_secrets_with_distinct_key_ids() =>
        Assert.True(Validate(TestSecrets.Primary, TestSecrets.Other, TestSecrets.Third).Succeeded);

    [Fact]
    public void Validation_leaves_equal_secrets_to_the_options_own_message() =>
        Assert.True(Validate(TestSecrets.Primary, TestSecrets.Primary, TestSecrets.Other, TestSecrets.Other).Succeeded);

    [Fact]
    public void Validation_skips_options_without_previous_secrets() =>
        Assert.True(Validate(TestSecrets.Primary).Skipped);

    private static ValidateOptionsResult Validate(string masterSecret, params string[] previousSecrets)
    {
        var options = new EncryptionOptions { MasterSecret = masterSecret };

        foreach (var secret in previousSecrets)
        {
            options.PreviousSecrets.Add(secret);
        }

        return new KeyIdCollisionValidator().Validate(Options.DefaultName, options);
    }
}
