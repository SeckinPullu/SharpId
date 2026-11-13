using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class UserTests
{
    [Fact]
    public void Register_creates_an_active_unconfirmed_user_with_a_time_ordered_id()
    {
        var user = User.Register("  ada@example.com ", "hash");

        Assert.Equal("ada@example.com", user.Email);
        Assert.Equal("hash", user.PasswordHash);
        Assert.True(user.IsActive);
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.FirstName);
        Assert.Null(user.LastName);
        Assert.Null(user.PhoneNumber);
        Assert.Equal(7, user.Id.Version);
    }

    [Fact]
    public void Register_gives_every_user_a_new_id() =>
        Assert.NotEqual(User.Register("a@example.com", "hash").Id, User.Register("a@example.com", "hash").Id);

    [Theory]
    [InlineData("", "hash")]
    [InlineData(" ", "hash")]
    [InlineData("no-at-sign", "hash")]
    [InlineData("ada@example.com", "")]
    [InlineData("ada@example.com", " ")]
    public void Register_rejects_invalid_values(string email, string passwordHash) =>
        Assert.ThrowsAny<ArgumentException>(() => User.Register(email, passwordHash));

    [Fact]
    public void Register_rejects_an_email_longer_than_the_limit() =>
        Assert.ThrowsAny<ArgumentException>(
            () => User.Register(new string('a', EmailAddress.MaxLength - 11) + "@example.com", "hash"));

    [Fact]
    public void Register_accepts_an_email_at_the_limit_after_trimming() =>
        Assert.Equal(
            EmailAddress.MaxLength,
            User.Register(" " + new string('a', EmailAddress.MaxLength - 12) + "@example.com ", "hash").Email.Length);

    [Fact]
    public void ChangePasswordHash_replaces_the_hash()
    {
        var user = User.Register("ada@example.com", "old");

        user.ChangePasswordHash("new");

        Assert.Equal("new", user.PasswordHash);
    }

    [Fact]
    public void ChangePasswordHash_rejects_a_blank_hash() =>
        Assert.ThrowsAny<ArgumentException>(() => User.Register("ada@example.com", "old").ChangePasswordHash(" "));

    [Fact]
    public void Deactivate_and_activate_toggle_the_user()
    {
        var user = User.Register("ada@example.com", "hash");

        user.Deactivate();
        Assert.False(user.IsActive);

        user.Activate();
        Assert.True(user.IsActive);
    }
}
