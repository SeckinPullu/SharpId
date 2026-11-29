using SharpId.Application.Authorization;

namespace SharpId.Application.UnitTests;

public sealed class UserSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(600, false)]
    [InlineData(420, false)]
    [InlineData(300, true)]
    public void A_session_is_older_than_max_age_only_after_it_passes(int maxAgeSeconds, bool older)
    {
        var session = new UserSession(Guid.NewGuid(), Now.AddMinutes(-7), "stamp");

        Assert.Equal(older, session.IsOlderThan(TimeSpan.FromSeconds(maxAgeSeconds), Now));
    }

    [Fact]
    public void A_session_with_an_unknown_sign_in_time_is_always_too_old()
    {
        Assert.True(new UserSession(Guid.NewGuid(), null, "stamp").IsOlderThan(TimeSpan.FromDays(1), Now));
    }

    [Fact]
    public void Only_the_subject_of_the_session_user_matches()
    {
        var userId = Guid.NewGuid();
        var session = new UserSession(userId, Now, "stamp");

        Assert.True(session.HasSubject(SubjectIdentifier.For(userId)));
        Assert.False(session.HasSubject(SubjectIdentifier.For(Guid.NewGuid())));
        Assert.False(session.HasSubject(null));
        Assert.False(session.HasSubject("not-a-guid"));
    }

    [Fact]
    public void The_security_stamp_stays_out_of_the_text_form() =>
        Assert.DoesNotContain("secret-stamp", new UserSession(Guid.NewGuid(), Now, "secret-stamp").ToString(), StringComparison.Ordinal);

    [Fact]
    public void A_session_counts_as_password_only_unless_it_says_otherwise()
    {
        var session = new UserSession(Guid.NewGuid(), Now, "stamp");

        Assert.Equal(["pwd"], session.Amr);
        Assert.Equal(["pwd", "otp", "mfa"], (session with { Amr = AuthenticationMethods.PasswordAndAuthenticator }).Amr);
    }
}
