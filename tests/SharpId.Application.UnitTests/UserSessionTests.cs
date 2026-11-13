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
        var session = new UserSession(Guid.NewGuid(), Now.AddMinutes(-7));

        Assert.Equal(older, session.IsOlderThan(TimeSpan.FromSeconds(maxAgeSeconds), Now));
    }

    [Fact]
    public void A_session_with_an_unknown_sign_in_time_is_always_too_old()
    {
        Assert.True(new UserSession(Guid.NewGuid(), null).IsOlderThan(TimeSpan.FromDays(1), Now));
    }

    [Fact]
    public void Only_the_subject_of_the_session_user_matches()
    {
        var userId = Guid.NewGuid();
        var session = new UserSession(userId, Now);

        Assert.True(session.HasSubject(SubjectIdentifier.For(userId)));
        Assert.False(session.HasSubject(SubjectIdentifier.For(Guid.NewGuid())));
        Assert.False(session.HasSubject(null));
        Assert.False(session.HasSubject("not-a-guid"));
    }
}
