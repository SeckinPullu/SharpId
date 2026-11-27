using System.Security.Cryptography;
using System.Text;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class UserTokenGeneratorTests
{
    private readonly UserTokenGenerator _generator = new();

    [Fact]
    public void Tokens_are_32_random_bytes_in_base64url()
    {
        var token = _generator.Generate().Token;

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.NotEqual(token, _generator.Generate().Token);
    }

    [Fact]
    public void The_stored_hash_is_the_unkeyed_sha256_of_the_token()
    {
        var generated = _generator.Generate();

        Assert.Equal(Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(generated.Token))), generated.Hash);
        Assert.Equal(generated.Hash, _generator.Hash(generated.Token));
        Assert.Equal(44, generated.Hash.Length);
    }

    [Fact]
    public void A_mangled_token_hashes_without_throwing() =>
        Assert.Equal(44, _generator.Hash("\ud800broken").Length);

    [Fact]
    public void A_generated_token_stays_out_of_its_text_form()
    {
        var generated = _generator.Generate();

        Assert.DoesNotContain(generated.Token, generated.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(generated.Hash, generated.ToString(), StringComparison.Ordinal);
    }
}
