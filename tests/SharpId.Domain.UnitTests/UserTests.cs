using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class UserTests
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromHours(1);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly LockoutPolicy Policy = new(MaxFailedAttempts, FailureWindow, LockoutDuration);
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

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

    [Fact]
    public void A_new_user_has_a_version_and_no_failures()
    {
        var user = User.Register("ada@example.com", "hash");

        Assert.NotEqual(Guid.Empty, user.Version);
        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
        Assert.False(user.IsLockedOut(Start));
    }

    [Fact]
    public void Failures_below_the_limit_are_counted_without_a_lockout()
    {
        var user = User.Register("ada@example.com", "hash");

        for (var attempt = 1; attempt < MaxFailedAttempts; attempt++)
        {
            Assert.False(Fail(user, Start.AddMinutes(attempt)));
        }

        Assert.Equal(MaxFailedAttempts - 1, user.AccessFailedCount);
        Assert.Equal(Start.AddMinutes(MaxFailedAttempts - 1), user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
        Assert.False(user.IsLockedOut(Start.AddMinutes(MaxFailedAttempts - 1)));
    }

    [Fact]
    public void The_failure_that_reaches_the_limit_locks_the_user_for_the_duration()
    {
        var user = User.Register("ada@example.com", "hash");
        var last = Start.AddMinutes(MaxFailedAttempts - 1);

        var locked = Enumerable.Range(0, MaxFailedAttempts).Select(attempt => Fail(user, Start.AddMinutes(attempt))).ToList();

        Assert.Equal([false, false, false, false, true], locked);
        Assert.Equal(last + LockoutDuration, user.LockoutEnd);
        Assert.True(user.IsLockedOut(last + LockoutDuration - TimeSpan.FromTicks(1)));
        Assert.False(user.IsLockedOut(last + LockoutDuration));
        Assert.Equal(last + LockoutDuration, user.LockedUntil(last));
        Assert.Null(user.LockedUntil(last + LockoutDuration));
    }

    [Fact]
    public void A_failure_older_than_the_window_no_longer_counts()
    {
        var user = User.Register("ada@example.com", "hash");
        Fail(user, Start);
        Fail(user, Start.AddMinutes(1));
        Fail(user, Start.AddMinutes(2));

        Fail(user, Start.AddMinutes(2) + FailureWindow + TimeSpan.FromSeconds(1));

        Assert.Equal(1, user.AccessFailedCount);
    }

    [Fact]
    public void The_window_is_measured_from_the_last_failure()
    {
        var user = User.Register("ada@example.com", "hash");
        var gap = FailureWindow - TimeSpan.FromMinutes(1);
        var now = Start;

        for (var attempt = 1; attempt < MaxFailedAttempts; attempt++)
        {
            Assert.False(Fail(user, now));
            now += gap;
        }

        Assert.True(Fail(user, now));
        Assert.Equal(now + LockoutDuration, user.LockoutEnd);
    }

    [Fact]
    public void A_failure_exactly_one_window_after_the_last_still_counts()
    {
        var user = User.Register("ada@example.com", "hash");
        Fail(user, Start);

        Fail(user, Start + FailureWindow);

        Assert.Equal(2, user.AccessFailedCount);
    }

    [Fact]
    public void Failures_during_a_lockout_change_nothing()
    {
        var user = LockedOut();
        var end = user.LockoutEnd;

        Assert.False(Fail(user, end!.Value.AddMinutes(-1)));

        Assert.Equal(MaxFailedAttempts, user.AccessFailedCount);
        Assert.Equal(end, user.LockoutEnd);
    }

    [Fact]
    public void A_failure_after_the_lockout_ended_starts_a_fresh_count()
    {
        var user = LockedOut();
        var end = user.LockoutEnd!.Value;

        Assert.False(Fail(user, end));

        Assert.Equal(1, user.AccessFailedCount);
        Assert.Equal(end, user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
    }

    [Fact]
    public void Clearing_forgets_the_failures_and_lifts_the_lockout()
    {
        var user = LockedOut();

        Assert.True(user.ClearAccessFailures());

        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
        Assert.False(user.ClearAccessFailures());
    }

    [Fact]
    public void Unlock_gives_the_user_every_attempt_again()
    {
        var user = LockedOut();
        var now = user.LockoutEnd!.Value.AddMinutes(-1);

        user.Unlock();

        Assert.False(user.IsLockedOut(now));
        Assert.False(Fail(user, now));
        Assert.Equal(1, user.AccessFailedCount);
    }

    [Fact]
    public void SetPassword_lifts_the_lockout()
    {
        var user = LockedOut();

        user.SetPassword("new");

        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
    }

    [Fact]
    public void UpgradePasswordHash_keeps_the_count()
    {
        var user = User.Register("ada@example.com", "hash");
        Fail(user, Start);

        user.UpgradePasswordHash("stronger");

        Assert.Equal(1, user.AccessFailedCount);
    }

    private static User LockedOut()
    {
        var user = User.Register("ada@example.com", "hash");

        for (var attempt = 0; attempt < MaxFailedAttempts; attempt++)
        {
            Fail(user, Start);
        }

        return user;
    }

    private static bool Fail(User user, DateTimeOffset now) =>
        user.RecordFailedSignIn(now, Policy);

    private static User Confirmed(User user)
    {
        typeof(User).GetProperty(nameof(User.EmailConfirmed))!.SetValue(user, true);

        return user;
    }
}
