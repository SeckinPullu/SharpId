using System.Text;
using SharpId.Application.Common;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class TotpServiceTests
{
    // The SHA-1 secret of the RFC 6238 appendix, whose 8-digit codes end in the 6 digits this server uses.
    private static readonly byte[] RfcKey = Encoding.ASCII.GetBytes("12345678901234567890");
    private static readonly string RfcSecret = Base32.Encode(RfcKey);
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_111_111_111);
    private readonly TotpService _totp = new();

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1_111_111_109L, "081804")]
    [InlineData(1_111_111_111L, "050471")]
    [InlineData(1_234_567_890L, "005924")]
    [InlineData(2_000_000_000L, "279037")]
    [InlineData(20_000_000_000L, "353130")]
    public void Codes_match_the_rfc_6238_test_vectors(long unixSeconds, string expected)
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);

        Assert.Equal(expected, TotpService.Code(RfcKey, TotpService.StepAt(time)));
        Assert.Equal(TotpService.StepAt(time), _totp.Verify(RfcSecret, expected, time, lastAcceptedStep: null));
    }

    [Fact]
    public void A_step_is_thirty_seconds_long()
    {
        Assert.Equal(1, TotpService.StepAt(DateTimeOffset.FromUnixTimeSeconds(59)));
        Assert.Equal(2, TotpService.StepAt(DateTimeOffset.FromUnixTimeSeconds(60)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void The_current_step_and_one_either_way_are_accepted(int offset)
    {
        var step = TotpService.StepAt(Now) + offset;

        Assert.Equal(step, _totp.Verify(RfcSecret, TotpService.Code(RfcKey, step), Now, lastAcceptedStep: null));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    [InlineData(10)]
    public void A_step_further_away_is_rejected(int offset)
    {
        var step = TotpService.StepAt(Now) + offset;

        Assert.Null(_totp.Verify(RfcSecret, TotpService.Code(RfcKey, step), Now, lastAcceptedStep: null));
    }

    [Fact]
    public void A_step_at_or_before_the_last_accepted_one_is_a_replay()
    {
        var step = TotpService.StepAt(Now);
        var code = TotpService.Code(RfcKey, step);

        Assert.Null(_totp.Verify(RfcSecret, code, Now, lastAcceptedStep: step));
        Assert.Null(_totp.Verify(RfcSecret, code, Now, lastAcceptedStep: step + 1));
        Assert.Equal(step, _totp.Verify(RfcSecret, code, Now, lastAcceptedStep: step - 1));
    }

    [Fact]
    public void After_a_later_step_an_earlier_one_in_the_window_is_rejected()
    {
        var earlier = TotpService.StepAt(Now) - 1;

        Assert.Null(_totp.Verify(RfcSecret, TotpService.Code(RfcKey, earlier), Now, lastAcceptedStep: earlier + 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("１２３４５６")]
    public void A_code_that_is_not_six_ascii_digits_is_rejected(string code) =>
        Assert.Null(_totp.Verify(RfcSecret, code, Now, lastAcceptedStep: null));

    [Fact]
    public void A_wrong_code_is_rejected()
    {
        var code = TotpService.Code(RfcKey, TotpService.StepAt(Now));
        var wrong = code == "000000" ? "000001" : "000000";

        Assert.Null(_totp.Verify(RfcSecret, wrong, Now, lastAcceptedStep: null));
    }

    [Fact]
    public void A_secret_that_is_not_base32_verifies_nothing() =>
        Assert.Null(_totp.Verify("not base32!", "287082", Now, lastAcceptedStep: null));

    [Fact]
    public void Secrets_are_twenty_random_bytes_in_unpadded_base32()
    {
        var secret = _totp.GenerateSecret();

        Assert.Equal(32, secret.Length);
        Assert.True(Base32.TryDecode(secret, out var bytes));
        Assert.Equal(20, bytes.Length);
        Assert.NotEqual(secret, _totp.GenerateSecret());
    }

    [Fact]
    public void The_uri_names_the_issuer_twice_and_escapes_the_label()
    {
        var uri = _totp.CreateUri("Sharp Id", "ada+1@example.com", "SECRET");

        Assert.Equal(
            "otpauth://totp/Sharp%20Id:ada%2B1%40example.com?secret=SECRET&issuer=Sharp%20Id&algorithm=SHA1&digits=6&period=30",
            uri);
    }
}
