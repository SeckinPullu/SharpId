using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class UserMfaTests
{
    private const string Secret = "JBSWY3DPEHPK3PXP";
    private static readonly string FirstHash = Hash('a');
    private static readonly string SecondHash = Hash('b');

    [Fact]
    public void A_new_user_has_no_mfa()
    {
        var user = NewUser();

        Assert.False(user.MfaEnabled);
        Assert.Null(user.TotpSecret);
        Assert.Null(user.LastTotpStep);
        Assert.Empty(user.RecoveryCodes);
    }

    [Fact]
    public void Enabling_stores_the_secret_the_accepted_step_and_the_recovery_codes_and_renews_the_stamp()
    {
        var user = NewUser();
        var stamp = user.SecurityStamp;

        Assert.True(user.EnableMfa(Secret, [FirstHash, SecondHash], acceptedStep: 42));

        Assert.True(user.MfaEnabled);
        Assert.Equal(Secret, user.TotpSecret);
        Assert.Equal(42, user.LastTotpStep);
        Assert.Equal([FirstHash, SecondHash], user.RecoveryCodes.Select(code => code.CodeHash).Order());
        Assert.NotEqual(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Enabling_changes_nothing_while_mfa_is_on_already()
    {
        var user = EnabledUser();
        var stamp = user.SecurityStamp;

        Assert.False(user.EnableMfa("OTHERSECRET", [SecondHash], acceptedStep: 99));

        Assert.Equal(Secret, user.TotpSecret);
        Assert.Equal(1, user.LastTotpStep);
        Assert.Equal(FirstHash, Assert.Single(user.RecoveryCodes).CodeHash);
        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Enabling_rejects_a_blank_secret(string secret) =>
        Assert.ThrowsAny<ArgumentException>(() => NewUser().EnableMfa(secret, [FirstHash], 1));

    [Fact]
    public void Enabling_rejects_a_missing_set_of_recovery_codes() =>
        Assert.ThrowsAny<ArgumentException>(() => NewUser().EnableMfa(Secret, [], 1));

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void Recovery_codes_must_be_hashes_of_the_stored_length(string hash) =>
        Assert.ThrowsAny<ArgumentException>(() => NewUser().EnableMfa(Secret, [hash], 1));

    [Fact]
    public void Disabling_removes_everything_and_renews_the_stamp()
    {
        var user = EnabledUser();
        var stamp = user.SecurityStamp;

        user.DisableMfa();

        Assert.False(user.MfaEnabled);
        Assert.Null(user.LastTotpStep);
        Assert.Empty(user.RecoveryCodes);
        Assert.NotEqual(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Disabling_while_mfa_is_off_is_an_error() =>
        Assert.Throws<InvalidOperationException>(() => NewUser().DisableMfa());

    [Fact]
    public void Resetting_while_mfa_is_on_removes_everything_and_renews_the_stamp()
    {
        var user = EnabledUser();
        var stamp = user.SecurityStamp;

        Assert.True(user.ResetMfa());

        Assert.False(user.MfaEnabled);
        Assert.Empty(user.RecoveryCodes);
        Assert.NotEqual(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Resetting_while_mfa_is_off_keeps_the_stamp()
    {
        var user = NewUser();
        var stamp = user.SecurityStamp;

        Assert.False(user.ResetMfa());

        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Replacing_recovery_codes_swaps_the_whole_set_and_keeps_the_stamp()
    {
        var user = EnabledUser();
        var stamp = user.SecurityStamp;

        user.ReplaceRecoveryCodes([SecondHash]);

        Assert.Equal(SecondHash, Assert.Single(user.RecoveryCodes).CodeHash);
        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Replacing_with_the_same_codes_again_leaves_one_set()
    {
        var user = EnabledUser();
        user.ReplaceRecoveryCodes([SecondHash]);
        var kept = user.RecoveryCodes.Single();

        user.ReplaceRecoveryCodes([SecondHash]);

        Assert.Same(kept, Assert.Single(user.RecoveryCodes));
    }

    [Fact]
    public void Replacing_recovery_codes_while_mfa_is_off_is_an_error() =>
        Assert.Throws<InvalidOperationException>(() => NewUser().ReplaceRecoveryCodes([FirstHash]));

    [Fact]
    public void A_later_step_is_accepted_once()
    {
        var user = EnabledUser();

        Assert.True(user.AcceptTotpStep(2));
        Assert.Equal(2, user.LastTotpStep);
        Assert.False(user.AcceptTotpStep(2));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_step_at_or_before_the_last_one_is_a_replay(long step)
    {
        var user = EnabledUser();

        Assert.False(user.AcceptTotpStep(step));
        Assert.Equal(1, user.LastTotpStep);
    }

    [Fact]
    public void No_step_is_accepted_while_mfa_is_off()
    {
        var user = NewUser();

        Assert.False(user.AcceptTotpStep(5));
        Assert.Null(user.LastTotpStep);
    }

    [Fact]
    public void A_recovery_code_is_consumed_once()
    {
        var user = EnabledUser();
        user.ReplaceRecoveryCodes([FirstHash, SecondHash]);
        var stamp = user.SecurityStamp;

        Assert.True(user.ConsumeRecoveryCode(FirstHash));
        Assert.False(user.ConsumeRecoveryCode(FirstHash));

        Assert.Equal(SecondHash, Assert.Single(user.RecoveryCodes).CodeHash);
        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Fact]
    public void An_unknown_recovery_code_is_not_consumed() =>
        Assert.False(EnabledUser().ConsumeRecoveryCode(SecondHash));

    [Fact]
    public void Setting_a_password_leaves_mfa_on()
    {
        var user = EnabledUser();

        user.SetPassword("new");

        Assert.True(user.MfaEnabled);
        Assert.Single(user.RecoveryCodes);
    }

    [Fact]
    public void Deactivating_leaves_mfa_on()
    {
        var user = EnabledUser();

        user.Deactivate();

        Assert.True(user.MfaEnabled);
    }

    private static User NewUser() => User.Register("ada@example.com", "hash");

    private static User EnabledUser()
    {
        var user = NewUser();
        user.EnableMfa(Secret, [FirstHash], acceptedStep: 1);

        return user;
    }

    private static string Hash(char character) => new(character, UserRecoveryCode.CodeHashLength);
}
