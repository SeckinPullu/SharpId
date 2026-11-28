using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class UserTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    private static readonly string FirstHash = Hash('a');
    private static readonly string SecondHash = Hash('b');

    [Fact]
    public void Issuing_stores_the_hash_with_its_creation_and_expiry()
    {
        var user = NewUser();

        user.IssueToken(UserTokenPurpose.PasswordReset, FirstHash, Now, Lifetime);

        var token = Assert.Single(user.Tokens);
        Assert.Equal(UserTokenPurpose.PasswordReset, token.Purpose);
        Assert.Equal(FirstHash, token.TokenHash);
        Assert.Equal(Now, token.CreatedAt);
        Assert.Equal(Now + Lifetime, token.ExpiresAt);
    }

    [Fact]
    public void Issuing_again_replaces_the_token_of_the_same_purpose_only()
    {
        var user = NewUser();
        user.IssueToken(UserTokenPurpose.PasswordReset, FirstHash, Now, Lifetime);
        user.IssueToken(UserTokenPurpose.EmailConfirmation, Hash('c'), Now, Lifetime);

        user.IssueToken(UserTokenPurpose.PasswordReset, SecondHash, Now.AddMinutes(5), Lifetime);

        Assert.Equal(2, user.Tokens.Count);
        var reset = Assert.Single(user.Tokens, token => token.Purpose == UserTokenPurpose.PasswordReset);
        Assert.Equal(SecondHash, reset.TokenHash);
        Assert.Equal(Now.AddMinutes(5), reset.CreatedAt);
        Assert.False(user.ConsumeToken(UserTokenPurpose.PasswordReset, FirstHash, Now.AddMinutes(6)));
    }

    [Fact]
    public void Consuming_removes_the_token_so_it_works_once()
    {
        var user = NewUser();
        user.IssueToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now, Lifetime);

        Assert.True(user.ConsumeToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now.AddMinutes(59)));
        Assert.False(user.ConsumeToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now.AddMinutes(59)));
        Assert.Empty(user.Tokens);
    }

    [Fact]
    public void A_token_fails_once_expired_and_stays_for_pruning()
    {
        var user = NewUser();
        user.IssueToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now, Lifetime);

        Assert.False(user.ConsumeToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now + Lifetime));
        Assert.Single(user.Tokens);
    }

    [Fact]
    public void A_token_fails_for_another_purpose_or_hash()
    {
        var user = NewUser();
        user.IssueToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now, Lifetime);

        Assert.False(user.ConsumeToken(UserTokenPurpose.PasswordReset, FirstHash, Now));
        Assert.False(user.ConsumeToken(UserTokenPurpose.EmailConfirmation, SecondHash, Now));
        Assert.Single(user.Tokens);
    }

    [Fact]
    public void The_cooldown_counts_from_the_latest_issue_per_purpose()
    {
        var user = NewUser();
        var cooldown = TimeSpan.FromMinutes(1);
        user.IssueToken(UserTokenPurpose.PasswordReset, FirstHash, Now, Lifetime);

        Assert.True(user.IssuedTokenWithin(UserTokenPurpose.PasswordReset, Now.AddSeconds(59), cooldown));
        Assert.False(user.IssuedTokenWithin(UserTokenPurpose.PasswordReset, Now.AddSeconds(60), cooldown));
        Assert.False(user.IssuedTokenWithin(UserTokenPurpose.EmailConfirmation, Now, cooldown));
    }

    [Fact]
    public void Changing_to_another_email_drops_every_token()
    {
        var user = WithBothTokens();

        user.ChangeEmail("grace@example.com");

        Assert.Empty(user.Tokens);
    }

    [Fact]
    public void Changing_only_the_case_of_the_email_keeps_the_confirmation_token()
    {
        var user = WithBothTokens();

        user.ChangeEmail("ADA@example.com");

        Assert.Equal(2, user.Tokens.Count);
    }

    [Fact]
    public void Setting_a_password_drops_the_reset_token_only()
    {
        var user = WithBothTokens();

        user.SetPassword("new-hash");

        Assert.Equal([UserTokenPurpose.EmailConfirmation], user.Tokens.Select(token => token.Purpose));
    }

    [Fact]
    public void Upgrading_the_hash_keeps_every_token()
    {
        var user = WithBothTokens();

        user.UpgradePasswordHash("stronger-hash");

        Assert.Equal(2, user.Tokens.Count);
    }

    [Fact]
    public void Deactivating_drops_every_token()
    {
        var user = WithBothTokens();

        user.Deactivate();

        Assert.Empty(user.Tokens);
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short")]
    public void Issuing_rejects_a_value_that_is_not_a_sha256_hash(string hash) =>
        Assert.ThrowsAny<ArgumentException>(() => NewUser().IssueToken(UserTokenPurpose.PasswordReset, hash, Now, Lifetime));

    [Fact]
    public void Issuing_rejects_a_lifetime_that_is_not_positive() =>
        Assert.ThrowsAny<ArgumentException>(() => NewUser().IssueToken(UserTokenPurpose.PasswordReset, FirstHash, Now, TimeSpan.Zero));

    private static User NewUser() => User.Register("ada@example.com", "hash");

    private static User WithBothTokens()
    {
        var user = NewUser();
        user.IssueToken(UserTokenPurpose.EmailConfirmation, FirstHash, Now, Lifetime);
        user.IssueToken(UserTokenPurpose.PasswordReset, SecondHash, Now, Lifetime);

        return user;
    }

    private static string Hash(char filler) => new string(filler, UserToken.TokenHashLength - 1) + "=";
}
