using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class LockoutPolicyTests
{
    [Fact]
    public void A_policy_keeps_its_values()
    {
        var policy = new LockoutPolicy(5, TimeSpan.FromHours(1), TimeSpan.FromMinutes(15));

        Assert.Equal(5, policy.MaxFailedAttempts);
        Assert.Equal(TimeSpan.FromHours(1), policy.FailureWindow);
        Assert.Equal(TimeSpan.FromMinutes(15), policy.Duration);
    }

    [Theory]
    [InlineData(0, 60, 15)]
    [InlineData(5, 0, 15)]
    [InlineData(5, 60, 0)]
    [InlineData(5, -1, 15)]
    public void A_policy_that_cannot_lock_is_rejected(int maxFailedAttempts, int windowMinutes, int durationMinutes) =>
        Assert.ThrowsAny<ArgumentOutOfRangeException>(
            () => new LockoutPolicy(maxFailedAttempts, TimeSpan.FromMinutes(windowMinutes), TimeSpan.FromMinutes(durationMinutes)));

    [Fact]
    public void RecordFailedSignIn_needs_a_policy() =>
        Assert.Throws<ArgumentNullException>(() => User.Register("ada@example.com", "hash").RecordFailedSignIn(DateTimeOffset.UtcNow, null!));
}
