using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Users;

namespace SharpId.Application.UnitTests;

public sealed class RecoveryCodesTests
{
    [Fact]
    public void Generates_ten_distinct_codes_of_four_groups_of_four_base32_characters()
    {
        var generated = RecoveryCodes.Generate();

        Assert.Equal(10, generated.Codes.Count);
        Assert.Equal(10, generated.Codes.Distinct().Count());
        Assert.All(generated.Codes, code => Assert.Matches("^[a-z2-7]{4}(-[a-z2-7]{4}){3}$", code));
    }

    [Fact]
    public void Hashes_match_the_shown_codes_in_order()
    {
        var generated = RecoveryCodes.Generate();

        Assert.Equal(generated.Codes.Select(code => RecoveryCodes.Hash(RecoveryCodes.Normalize(code)!)), generated.Hashes);
        Assert.All(generated.Hashes, hash => Assert.Equal(44, hash.Length));
    }

    [Fact]
    public void The_hash_is_the_unkeyed_sha256_of_the_capitalised_code_without_dashes() =>
        Assert.Equal(
            Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes("ABCDEFGH23456723"))),
            RecoveryCodes.Hash("ABCDEFGH23456723"));

    [Theory]
    [InlineData("abcd-efgh-2345-6723")]
    [InlineData("ABCD-EFGH-2345-6723")]
    [InlineData("abcdefgh23456723")]
    [InlineData("  abcd efgh 2345 6723 ")]
    [InlineData("abcd-efgh 2345-6723\t")]
    public void Input_ignores_dashes_spaces_and_case(string input) =>
        Assert.Equal("ABCDEFGH23456723", RecoveryCodes.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123456")]
    [InlineData("abcd-efgh-2345-672")]
    [InlineData("abcd-efgh-2345-67234")]
    [InlineData("abcd-efgh-2345-6781")]
    [InlineData("abcd-efgh-2345-672!")]
    public void Input_that_cannot_be_a_recovery_code_is_refused(string? input) =>
        Assert.Null(RecoveryCodes.Normalize(input));

    [Fact]
    public void A_generated_code_survives_formatting_and_parsing()
    {
        var code = RecoveryCodes.Generate().Codes[0];

        Assert.Equal(code, RecoveryCodes.Format(RecoveryCodes.Normalize(code.ToUpperInvariant().Replace("-", " "))!));
    }

    [Fact]
    public void The_text_form_hides_the_codes() =>
        Assert.DoesNotContain("-", RecoveryCodes.Generate().ToString(), StringComparison.Ordinal);
}
