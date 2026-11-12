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
            () => User.Register(new string('a', User.MaxEmailLength - 11) + "@example.com", "hash"));

    [Fact]
    public void Register_accepts_an_email_at_the_limit_after_trimming() =>
        Assert.Equal(
            User.MaxEmailLength,
            User.Register(" " + new string('a', User.MaxEmailLength - 12) + "@example.com ", "hash").Email.Length);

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

    [Theory]
    [InlineData(" Ada@Example.COM ", "ada@example.com")]
    [InlineData("İREM@example.com", "irem@example.com")]
    [InlineData("IŞIK@example.com", "işik@example.com")]
    [InlineData("ılık@example.com", "ılık@example.com")]
    [InlineData("Café@example.com", "café@example.com")]
    public void NormalizeEmail_trims_composes_and_lowercases_without_culture(string email, string expected) =>
        Assert.Equal(expected, User.NormalizeEmail(email));

    [Fact]
    public void NormalizeEmail_ignores_the_current_culture()
    {
        var original = Thread.CurrentThread.CurrentCulture;

        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");

            Assert.Equal("info@example.com", User.NormalizeEmail("INFO@example.com"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = original;
        }
    }
}
