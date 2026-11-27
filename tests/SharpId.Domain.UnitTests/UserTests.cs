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
    public void SetPassword_replaces_the_hash_and_renews_the_security_stamp()
    {
        var user = User.Register("ada@example.com", "old");
        var stamp = user.SecurityStamp;

        user.SetPassword("new");

        Assert.Equal("new", user.PasswordHash);
        Assert.NotEqual(stamp, user.SecurityStamp);
    }

    [Fact]
    public void UpgradePasswordHash_replaces_the_hash_and_keeps_the_security_stamp()
    {
        var user = User.Register("ada@example.com", "old");
        var stamp = user.SecurityStamp;

        user.UpgradePasswordHash("stronger");

        Assert.Equal("stronger", user.PasswordHash);
        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Fact]
    public void Password_changes_reject_a_blank_hash()
    {
        var user = User.Register("ada@example.com", "old");

        Assert.ThrowsAny<ArgumentException>(() => user.SetPassword(" "));
        Assert.ThrowsAny<ArgumentException>(() => user.UpgradePasswordHash(" "));
    }

    [Fact]
    public void Every_user_gets_a_random_security_stamp()
    {
        var first = User.Register("a@example.com", "hash").SecurityStamp;

        Assert.Matches("^[0-9a-f]{32}$", first);
        Assert.NotEqual(first, User.Create("a@example.com", passwordHash: null).SecurityStamp);
    }

    [Fact]
    public void ConfirmEmail_marks_the_email_confirmed()
    {
        var user = User.Register("ada@example.com", "hash");

        user.ConfirmEmail();

        Assert.True(user.EmailConfirmed);
    }

    [Fact]
    public void Deactivate_and_activate_toggle_the_user()
    {
        var user = User.Register("ada@example.com", "hash");

        user.Deactivate();
        Assert.False(user.IsActive);

        user.Activate();
        Assert.True(user.IsActive);
    }

    [Fact]
    public void Create_accepts_a_user_without_a_password()
    {
        var user = User.Create("ada@example.com", passwordHash: null);

        Assert.Null(user.PasswordHash);
        Assert.False(user.HasPassword);
        Assert.True(user.IsActive);
    }

    [Fact]
    public void Create_rejects_a_blank_password_hash() =>
        Assert.ThrowsAny<ArgumentException>(() => User.Create("ada@example.com", " "));

    [Fact]
    public void UpdateProfile_trims_values_and_stores_blanks_as_null()
    {
        var user = User.Register("ada@example.com", "hash");

        user.UpdateProfile("  Ada ", " ", "+905551234567");

        Assert.Equal("Ada", user.FirstName);
        Assert.Null(user.LastName);
        Assert.Equal("+905551234567", user.PhoneNumber);
    }

    [Fact]
    public void Changing_to_another_email_needs_a_new_confirmation()
    {
        var user = Confirmed(User.Register("ada@example.com", "hash"));

        user.ChangeEmail("grace@example.com");

        Assert.Equal("grace@example.com", user.Email);
        Assert.False(user.EmailConfirmed);
    }

    [Fact]
    public void Changing_only_the_case_of_the_email_keeps_its_confirmation()
    {
        var user = Confirmed(User.Register("ada@example.com", "hash"));

        user.ChangeEmail(" Ada@Example.com ");

        Assert.Equal("Ada@Example.com", user.Email);
        Assert.True(user.EmailConfirmed);
    }

    [Fact]
    public void ChangeEmail_rejects_an_address_without_an_at_sign() =>
        Assert.ThrowsAny<ArgumentException>(() => User.Register("ada@example.com", "hash").ChangeEmail("ada"));

    [Fact]
    public void A_role_is_held_once_and_removed_once()
    {
        var user = User.Register("ada@example.com", "hash");
        var role = Role.Create("admin", description: null);

        Assert.True(user.AssignRole(role));
        Assert.False(user.AssignRole(role));
        Assert.Equal([role], user.Roles);
        Assert.True(user.RemoveRole(role));
        Assert.False(user.RemoveRole(role));
        Assert.Empty(user.Roles);
    }

    private static User Confirmed(User user)
    {
        typeof(User).GetProperty(nameof(User.EmailConfirmed))!.SetValue(user, true);

        return user;
    }
}
