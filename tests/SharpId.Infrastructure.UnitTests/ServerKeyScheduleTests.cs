using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;
using static SharpId.Infrastructure.UnitTests.TestServerKeys;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyScheduleTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ServerKeySchedule Schedule = ServerKeySchedule.ForRefreshTokenLifetime(TimeSpan.FromDays(14));

    [Fact]
    public void Retired_keys_are_kept_for_the_refresh_token_lifetime_and_a_day() =>
        Assert.Equal(TimeSpan.FromDays(15), Schedule.Retention);

    [Fact]
    public void The_first_signing_key_signs_at_once()
    {
        var first = Created(ServerKeyPurpose.Signing, 1, Start);

        Assert.Equal([first], ServerKeySchedule.InUseOrder([first], ServerKeyPurpose.Signing, Start));
    }

    [Fact]
    public void A_new_signing_key_is_published_for_two_days_before_it_signs()
    {
        var first = Created(ServerKeyPurpose.Signing, 1, Start);
        var second = Created(ServerKeyPurpose.Signing, 2, Start.AddDays(88));
        ServerKey[] keys = [first, second];

        Assert.Equal([first, second], ServerKeySchedule.InUseOrder(keys, ServerKeyPurpose.Signing, Start.AddDays(89.9)));
        Assert.Equal([second, first], ServerKeySchedule.InUseOrder(keys, ServerKeyPurpose.Signing, Start.AddDays(90)));
    }

    [Fact]
    public void A_new_encryption_key_encrypts_at_once()
    {
        var first = Created(ServerKeyPurpose.Encryption, 1, Start);
        var second = Created(ServerKeyPurpose.Encryption, 2, Start.AddDays(90));

        Assert.Equal([second, first], ServerKeySchedule.InUseOrder([first, second], ServerKeyPurpose.Encryption, Start.AddDays(90)));
    }

    [Fact]
    public void Keys_of_another_purpose_are_ignored() =>
        Assert.Empty(ServerKeySchedule.InUseOrder([Created(ServerKeyPurpose.Encryption, 1, Start)], ServerKeyPurpose.Signing, Start));

    [Fact]
    public void A_signing_successor_is_due_two_days_before_the_rotation_period_ends()
    {
        ServerKey[] keys = [Created(ServerKeyPurpose.Signing, 1, Start)];

        Assert.False(ServerKeySchedule.NeedsSuccessor(keys, ServerKeyPurpose.Signing, Start.AddDays(87.9)));
        Assert.True(ServerKeySchedule.NeedsSuccessor(keys, ServerKeyPurpose.Signing, Start.AddDays(88)));
    }

    [Fact]
    public void An_encryption_successor_is_due_when_the_rotation_period_ends()
    {
        ServerKey[] keys = [Created(ServerKeyPurpose.Encryption, 1, Start)];

        Assert.False(ServerKeySchedule.NeedsSuccessor(keys, ServerKeyPurpose.Encryption, Start.AddDays(89.9)));
        Assert.True(ServerKeySchedule.NeedsSuccessor(keys, ServerKeyPurpose.Encryption, Start.AddDays(90)));
    }

    [Fact]
    public void A_successor_is_due_when_there_is_no_key_at_all() =>
        Assert.True(ServerKeySchedule.NeedsSuccessor([], ServerKeyPurpose.Signing, Start));

    [Fact]
    public void Only_the_newest_key_decides_whether_a_successor_is_due()
    {
        ServerKey[] keys = [Created(ServerKeyPurpose.Signing, 1, Start), Created(ServerKeyPurpose.Signing, 2, Start.AddDays(88))];

        Assert.False(ServerKeySchedule.NeedsSuccessor(keys, ServerKeyPurpose.Signing, Start.AddDays(100)));
    }

    [Fact]
    public void An_immediate_key_is_needed_without_keys_or_when_every_key_is_overdue()
    {
        ServerKey[] keys = [Created(ServerKeyPurpose.Signing, 1, Start)];

        Assert.True(ServerKeySchedule.NeedsImmediateKey([], ServerKeyPurpose.Signing, Start));
        Assert.False(ServerKeySchedule.NeedsImmediateKey(keys, ServerKeyPurpose.Signing, Start.AddDays(91.9)));
        Assert.True(ServerKeySchedule.NeedsImmediateKey(keys, ServerKeyPurpose.Signing, Start.AddDays(92)));
    }

    [Fact]
    public void A_key_created_because_the_others_were_overdue_signs_at_once()
    {
        // For example after a mounted certificate signed for months and was removed again.
        var stale = Created(ServerKeyPurpose.Signing, 1, Start);
        var replacement = Created(ServerKeyPurpose.Signing, 2, Start.AddDays(200));

        Assert.Equal(
            [replacement, stale],
            ServerKeySchedule.InUseOrder([stale, replacement], ServerKeyPurpose.Signing, Start.AddDays(200)));
    }

    [Fact]
    public void A_retired_key_is_deleted_once_its_successor_signed_for_the_retention()
    {
        var first = Created(ServerKeyPurpose.Signing, 1, Start);
        var second = Created(ServerKeyPurpose.Signing, 2, Start.AddDays(88));
        ServerKey[] keys = [first, second];

        // The successor signs from day 90 and the retention is 15 days.
        Assert.Empty(Schedule.Expired(keys, ServerKeyPurpose.Signing, Start.AddDays(104.9)));
        Assert.Equal([first], Schedule.Expired(keys, ServerKeyPurpose.Signing, Start.AddDays(105)));
    }

    [Fact]
    public void A_retired_encryption_key_is_deleted_once_its_successor_encrypted_for_the_retention()
    {
        var first = Created(ServerKeyPurpose.Encryption, 1, Start);
        var second = Created(ServerKeyPurpose.Encryption, 2, Start.AddDays(90));

        Assert.Equal([first], Schedule.Expired([first, second], ServerKeyPurpose.Encryption, Start.AddDays(105)));
    }

    [Fact]
    public void The_key_in_use_and_newer_keys_are_never_deleted()
    {
        var first = Created(ServerKeyPurpose.Signing, 1, Start);

        Assert.Empty(Schedule.Expired([first], ServerKeyPurpose.Signing, Start.AddDays(1_000)));
    }
}
