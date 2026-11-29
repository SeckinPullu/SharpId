using System.Text;
using SharpId.Application.Common;

namespace SharpId.Application.UnitTests;

public sealed class Base32Tests
{
    // The test vectors of RFC 4648 section 10, without padding.
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Encodes_the_rfc_vectors(string text, string expected) =>
        Assert.Equal(expected, Base32.Encode(Encoding.ASCII.GetBytes(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("MY", "f")]
    [InlineData("MZXW6YTBOI", "foobar")]
    [InlineData("mzxw6ytboi", "foobar")]
    public void Decodes_the_rfc_vectors_in_any_case(string encoded, string expected)
    {
        Assert.True(Base32.TryDecode(encoded, out var data));
        Assert.Equal(expected, Encoding.ASCII.GetString(data));
    }

    [Theory]
    [InlineData("MZXW6YTBO1")]
    [InlineData("MZXW 6YTB")]
    [InlineData("MZXW6YTB=")]
    public void Refuses_characters_outside_the_alphabet(string encoded) =>
        Assert.False(Base32.TryDecode(encoded, out _));

    [Fact]
    public void Round_trips_random_data()
    {
        var data = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);

        Assert.True(Base32.TryDecode(Base32.Encode(data), out var decoded));
        Assert.Equal(data, decoded);
    }
}
